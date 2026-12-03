using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Disenos;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Dominio.Pedidos;

namespace BlackHellHeim.Aplicacion.Pedidos;

/// <param name="Confirmar">Bandera real (<c>Printful__ConfirmarPedidosReales</c>): confirmar genera cobro.</param>
public sealed record OpcionesBorrador(bool Confirmar, string Posicion, string Tecnica);

public interface IRepositorioBorradores
{
    Task<BorradorPedido?> ObtenerAsync(Guid pedidoId, CancellationToken cancelacion);

    /// <summary>Guarda el borrador (nuevo o cambiado); false si otra instancia registró antes el mismo pedido.</summary>
    Task<bool> GuardarAsync(BorradorPedido borrador, CancellationToken cancelacion);
}

public sealed record MensajePendiente(Guid Id, string Carga, int Intentos);

/// <summary>Consumo de la tabla outbox. Todo cambio va condicionado al número de intentos leído o reclamado.</summary>
public interface IRepositorioSalida
{
    Task<IReadOnlyList<MensajePendiente>> ListarVencidosAsync(string tipo, DateTimeOffset ahora, int maximo, CancellationToken cancelacion);

    /// <summary>Suma un intento y aparta el mensaje hasta <paramref name="apartadoHasta"/>; false si otra instancia ganó.</summary>
    Task<bool> ReclamarAsync(Guid id, int intentosLeidos, DateTimeOffset ahora, DateTimeOffset apartadoHasta, CancellationToken cancelacion);

    /// <summary><paramref name="procesado"/> con error nulo = éxito; con error = falla definitiva; sin procesado = reintento.</summary>
    Task AnotarAsync(Guid id, int intentos, DateTimeOffset? procesado, DateTimeOffset? proximo, string? error, CancellationToken cancelacion);
}

public enum ResultadoBorrador { Creado, Confirmado, Descartado, Fallido }

public sealed record ResultadoCrearBorrador(ResultadoBorrador Resultado, string? Motivo = null);

/// <summary>Crea (o reutiliza) el borrador en el proveedor. Las fallas temporales salen como excepción.</summary>
public sealed class CrearBorradorPrintful(
    IRepositorioPedidos pedidos, IRepositorioBorradores borradores, IRepositorioDisenos disenos, IRepositorioCarritos catalogo,
    IProveedorImpresion proveedor, OpcionesBorrador opciones, TimeProvider reloj)
{
    public async Task<ResultadoCrearBorrador> EjecutarAsync(Guid pedidoId, CancellationToken cancelacion)
    {
        var pedido = await pedidos.ObtenerPorIdAsync(pedidoId, cancelacion);
        if (pedido is null) return new(ResultadoBorrador.Fallido, "No existe el pedido del mensaje.");
        if (pedido.Estado == EstadoPedido.PendientePago) return await FalloAsync(pedidoId, "El pedido sigue pendiente de pago.", cancelacion);
        if (pedido.Estado != EstadoPedido.Pagado) return new(ResultadoBorrador.Descartado); // cancelado, reembolsado o ya avanzado

        var borrador = await borradores.ObtenerAsync(pedidoId, cancelacion);
        if (borrador?.Estado == EstadoBorrador.Creado && !opciones.Confirmar) return new(ResultadoBorrador.Creado);

        // Formato sin guiones (32 caracteres): la documentación no fija el máximo de external_id.
        var externalId = pedido.Id.ToString("N");
        var remoto = await proveedor.ObtenerPedidoPorExternalIdAsync(externalId, cancelacion);
        if (remoto is null)
        {
            var (solicitud, motivo) = await ArmarAsync(pedido, externalId, cancelacion);
            if (solicitud is null) return await FalloAsync(pedidoId, motivo!, cancelacion);
            try
            {
                remoto = await proveedor.CrearPedidoBorradorAsync(solicitud, cancelacion);
            }
            catch (PedidoRechazadoException e)
            {
                // Puede ser un external_id que otra instancia acaba de crear (el error de repetido no está documentado).
                remoto = await proveedor.ObtenerPedidoPorExternalIdAsync(externalId, cancelacion);
                if (remoto is null) return await FalloAsync(pedidoId, e.Message, cancelacion);
            }
        }

        if (remoto.Estado == "canceled") return await FalloAsync(pedidoId, "El pedido está cancelado en Printful.", cancelacion);

        borrador ??= BorradorPedido.Nuevo(pedidoId, reloj.GetUtcNow());
        borrador.RegistrarCreado(remoto.Id, reloj.GetUtcNow());
        await GuardarAsync(borrador, cancelacion);
        if (!opciones.Confirmar) return new(ResultadoBorrador.Creado);

        // draft y failed admiten confirmación; en otro estado ya se envió a producción.
        if (remoto.Estado is "draft" or "failed") await proveedor.ConfirmarPedidoAsync(externalId, cancelacion);
        borrador.Confirmar(reloj.GetUtcNow());
        pedido.IniciarProduccion(reloj.GetUtcNow());
        // Mismo contexto: pedido y borrador se guardan en una transacción.
        if (!await pedidos.GuardarAsync(pedido, null, cancelacion))
            throw new InvalidOperationException("El pedido cambió mientras se confirmaba.");
        await GuardarAsync(borrador, cancelacion);
        return new(ResultadoBorrador.Confirmado);
    }

    /// <summary>Deja la alerta consultable (<c>BorradoresPedido</c> en <c>Fallido</c>).</summary>
    public async Task RegistrarFalloAsync(Guid pedidoId, string motivo, CancellationToken cancelacion)
    {
        if (await pedidos.ObtenerPorIdAsync(pedidoId, cancelacion) is null) return;
        var borrador = await borradores.ObtenerAsync(pedidoId, cancelacion) ?? BorradorPedido.Nuevo(pedidoId, reloj.GetUtcNow());
        if (borrador.Estado == EstadoBorrador.Confirmado) return;
        borrador.Fallar(motivo, reloj.GetUtcNow());
        await GuardarAsync(borrador, cancelacion);
    }

    private async Task<ResultadoCrearBorrador> FalloAsync(Guid pedidoId, string motivo, CancellationToken cancelacion)
    {
        await RegistrarFalloAsync(pedidoId, motivo, cancelacion);
        return new(ResultadoBorrador.Fallido, motivo);
    }

    private async Task GuardarAsync(BorradorPedido borrador, CancellationToken cancelacion)
    {
        if (!await borradores.GuardarAsync(borrador, cancelacion))
            throw new InvalidOperationException("Otra instancia registró el borrador.");
    }

    private async Task<(SolicitudPedidoProveedor? Solicitud, string? Motivo)> ArmarAsync(Pedido p, string externalId, CancellationToken cancelacion)
    {
        // Los exige el pedido al crearse; se revisan por si llega un dato vacío por otra vía.
        string[] obligatorios = [p.DestinatarioNombre, p.Calle, p.Ciudad, p.EstadoDomicilio, p.CodigoPostal, p.Telefono];
        if (obligatorios.Any(string.IsNullOrWhiteSpace)) return (null, "Al domicilio le faltan datos obligatorios.");

        var ids = await catalogo.IdsProveedorAsync([.. p.Lineas.Select(l => l.VarianteId).Distinct()], cancelacion);
        var lineas = new List<LineaPedidoProveedor>();
        foreach (var l in p.Lineas)
        {
            var diseno = await disenos.ObtenerAsync(l.DisenoId, cancelacion);
            if (diseno?.ArchivoArte is not { } arte) return (null, $"El diseño {l.DisenoId} no tiene arte.");
            if (diseno.Variantes.FirstOrDefault(v => v.Id == l.VarianteId) is not { Activa: true } || !ids.TryGetValue(l.VarianteId, out var idProveedor))
                return (null, $"La variante {l.VarianteId} ya no está activa en el diseño.");
            lineas.Add(new LineaPedidoProveedor(idProveedor, l.Cantidad, arte.Url, opciones.Posicion, opciones.Tecnica));
        }

        // México sin state_code: la documentación no lo exige y no publica sus códigos; va el nombre del estado.
        var destinatario = new DestinatarioProveedor(p.DestinatarioNombre, p.Telefono, p.Calle, p.Ciudad, p.EstadoDomicilio, p.CodigoPostal, "MX");
        return (new SolicitudPedidoProveedor(externalId, p.MetodoEnvioId, destinatario, lineas), null);
    }
}
