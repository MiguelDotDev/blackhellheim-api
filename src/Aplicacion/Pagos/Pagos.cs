using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Pagos;
using BlackHellHeim.Dominio.Pedidos;
using Mediator;

namespace BlackHellHeim.Aplicacion.Pagos;

public sealed record SolicitudSesionPago(Guid PedidoId, long MontoCentavos, IReadOnlyList<string> Metodos);

public sealed record SesionPago(string Id, string Url, DateTimeOffset ExpiraUtc);

public sealed record SesionPagoDto(string Url, DateTimeOffset ExpiraUtc);

/// <param name="Disponible">false sin clave o sin URLs de retorno: el pago responde 503.</param>
public sealed record OpcionesPago(bool Disponible, IReadOnlyList<string> Metodos);

/// <summary>Puerto de la pasarela (constitución VII).</summary>
public interface IPasarelaPago
{
    Task<SesionPago> CrearSesionAsync(SolicitudSesionPago solicitud, CancellationToken cancelacion);
}

public interface IRepositorioPagos
{
    Task<IReadOnlyList<IntentoPago>> ListarAsync(Guid pedidoId, CancellationToken cancelacion);

    Task<IntentoPago?> ObtenerPorSesionAsync(string sesionId, CancellationToken cancelacion);

    /// <summary>
    /// Guarda en una transacción el pedido refrescado, el intento nuevo y los intentos modificados;
    /// false si otra petición ganó (intento vigente único o pedido cambiado): no se guarda nada.
    /// </summary>
    Task<bool> GuardarInicioAsync(Pedido pedido, IntentoPago nuevo, CancellationToken cancelacion);

    /// <summary>Guarda los cambios de un intento; false si otra petición lo cambió antes (se descarta lo leído).</summary>
    Task<bool> GuardarAsync(IntentoPago intento, CancellationToken cancelacion);
}

public sealed record IniciarPagoComando(Guid UsuarioId, Guid PedidoId) : ICommand<ResultadoCasoDeUso<SesionPagoDto>>;

public sealed class ManejadorIniciarPago(
    IRepositorioPedidos pedidos, IRepositorioPagos pagos, IPasarelaPago pasarela, ManejadorRecalcularPedidoPendiente recalculo,
    OpcionesPago opciones, TimeProvider reloj, IContextoEjecucion contexto)
    : ICommandHandler<IniciarPagoComando, ResultadoCasoDeUso<SesionPagoDto>>
{
    private const int Intentos = 3;
    private const decimal OxxoMinimoMxn = 10m, OxxoMaximoMxn = 10_000m;

    public async ValueTask<ResultadoCasoDeUso<SesionPagoDto>> Handle(IniciarPagoComando c, CancellationToken cancelacion)
    {
        if (!opciones.Disponible) return Fallo(ErrorUniforme.PagoNoConfigurado(contexto.IdCorrelacion));

        // Si otra petición gana al guardar, la vuelta siguiente relee y devuelve su sesión.
        for (var vuelta = 0; vuelta < Intentos; vuelta++)
        {
            var pedido = await pedidos.ObtenerAsync(c.UsuarioId, c.PedidoId, cancelacion);
            if (pedido is null) return Fallo(ErrorUniforme.NoEncontrado("No existe ese pedido.", contexto.IdCorrelacion));
            if (pedido.Estado != EstadoPedido.PendientePago) return Conflicto("El pedido ya no está pendiente de pago.");

            var previos = await pagos.ListarAsync(pedido.Id, cancelacion);
            if (previos.Any(i => i.Alerta is not null)) return Conflicto("Hay un cobro de este pedido en revisión; escríbenos antes de volver a pagar.");
            if (previos.Any(i => i.Estado == EstadoIntento.Pendiente)) return Conflicto("Ya hay una ficha de pago pendiente para este pedido.");
            var ahora = reloj.GetUtcNow();
            if (previos.FirstOrDefault(i => i.Reutilizable(ahora)) is { } vigente) return Exito(vigente.Url, vigente.ExpiraUtc);

            var (calculo, error) = await recalculo.CotizarAsync(pedido, cancelacion);
            if (error is not null) return Fallo(error);
            var total = calculo!.Lineas.Sum(l => l.PrecioUnitarioMxn * l.Cantidad) + calculo.Envio.CostoMxn;
            var metodos = opciones.Metodos.Where(m => m != "oxxo" || total is >= OxxoMinimoMxn and <= OxxoMaximoMxn).ToList();
            if (metodos.Count == 0)
                return Fallo(ErrorUniforme.DeValidacion([new ErrorCampo("metodoPago", "Ningún método de pago admite el total de este pedido.")], contexto.IdCorrelacion));

            var centavos = (long)(total * 100);
            var sesion = await pasarela.CrearSesionAsync(new SolicitudSesionPago(pedido.Id, centavos, metodos), cancelacion);

            ahora = reloj.GetUtcNow();
            foreach (var anterior in previos.Where(i => i.Estado == EstadoIntento.Creado)) anterior.Expirar(ahora);
            pedido.Refrescar(calculo.Lineas, calculo.Envio, ahora);
            if (await pagos.GuardarInicioAsync(pedido, IntentoPago.Crear(pedido.Id, sesion.Id, sesion.Url, centavos, sesion.ExpiraUtc, ahora), cancelacion))
                return Exito(sesion.Url, sesion.ExpiraUtc);
        }

        return Conflicto("El pedido cambió al mismo tiempo desde otra solicitud. Vuelve a intentarlo.");
    }

    private static ResultadoCasoDeUso<SesionPagoDto> Exito(string url, DateTimeOffset expira) => ResultadoCasoDeUso<SesionPagoDto>.Exito(new(url, expira));

    private static ResultadoCasoDeUso<SesionPagoDto> Fallo(ErrorUniforme e) => ResultadoCasoDeUso<SesionPagoDto>.Fallo(e);

    private ResultadoCasoDeUso<SesionPagoDto> Conflicto(string mensaje) => Fallo(ErrorUniforme.Conflicto(mensaje, contexto.IdCorrelacion));
}
