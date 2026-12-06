using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Creadoras;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Pagos;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Dominio.Creadoras;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pagos;
using BlackHellHeim.Dominio.Pedidos;
using Mediator;

namespace BlackHellHeim.Aplicacion.Pedidos;

public sealed record DomicilioSolicitud(string? Destinatario, string? Telefono, string? Calle, string? Ciudad, string? Estado, string? CodigoPostal);

public sealed record LineaPedidoSolicitud(string? DisenoSlug, Guid VarianteId, int Cantidad);

public sealed class CrearPedidoSolicitud
{
    /// <summary>Nunca nulo en el esquema: si falta, se valida cada campo; un <c>null</c> explícito lo atrapa el validador.</summary>
    public DomicilioSolicitud Domicilio { get; init; } = new(null, null, null, null, null, null);
    public IReadOnlyList<LineaPedidoSolicitud>? Lineas { get; init; }
    public string? MetodoEnvioId { get; init; }
    /// <summary>Opcional (HU-31); vacío es «sin código».</summary>
    public string? CodigoCreadora { get; init; }
}

public sealed record LineaPedidoDto(string DisenoSlug, string DisenoNombre, Guid VarianteId, string Color, string Talla, int Cantidad, decimal PrecioUnitarioMxn);

public sealed record PedidoDto(
    Guid Id, string Estado, IReadOnlyList<LineaPedidoDto> Lineas, decimal SubtotalMxn, decimal EnvioMxn, decimal TotalMxn,
    DomicilioSolicitud Domicilio, string MetodoEnvioNombre, DateTimeOffset CreadoUtc, DateTimeOffset? PagadoUtc, string? CodigoCreadora,
    IReadOnlyList<SeguimientoEnvioDto> Envios);

/// <summary>Un paquete del pedido (HU-32). <c>Url</c> es siempre https o null.</summary>
public sealed record SeguimientoEnvioDto(string? Transportista, string? Numero, string? Url, DateTimeOffset EnviadoUtc);

/// <summary>Elemento del historial (HU-34): <c>Lineas</c> cuenta líneas y <c>Piezas</c> suma sus cantidades.</summary>
public sealed record PedidoResumenDto(Guid Id, DateTimeOffset CreadoUtc, string Estado, decimal TotalMxn, int Lineas, int Piezas);

public sealed record PaginaPedidosDto(IReadOnlyList<PedidoResumenDto> Elementos, int Pagina, int Tamano, int Total);

/// <summary>Suma de pedidos por (código de creadora, estado); el código nulo es «sin código».</summary>
public sealed record TotalPedidos(string? CodigoCreadora, EstadoPedido Estado, int Pedidos, decimal TotalMxn);

public sealed record ResultadoCrearPedido(PedidoDto Pedido, bool Creado);

public interface IRepositorioPedidos
{
    Task<Pedido?> ObtenerAsync(Guid usuarioId, Guid pedidoId, CancellationToken cancelacion);
    /// <summary>Una página de los pedidos de la usuaria, del más reciente al más antiguo, y cuántos tiene en total.</summary>
    Task<(IReadOnlyList<Pedido> Pedidos, int Total)> ListarAsync(Guid usuarioId, int pagina, int tamano, CancellationToken cancelacion);

    /// <summary>Administración (HU-38): como <see cref="ListarAsync"/> pero de todas las usuarias; <c>estados</c> o <c>codigo</c> nulos no filtran.</summary>
    Task<(IReadOnlyList<Pedido> Pedidos, int Total)> ListarTodosAsync(IReadOnlyCollection<EstadoPedido>? estados, string? codigo, int pagina, int tamano, CancellationToken cancelacion);

    Task<IReadOnlyList<TotalPedidos>> TotalizarAsync(CancellationToken cancelacion);

    Task<Pedido?> ObtenerPorIdAsync(Guid pedidoId, CancellationToken cancelacion);
    Task<Pedido?> ObtenerPorClaveAsync(Guid usuarioId, string clave, CancellationToken cancelacion);

    /// <summary>Inserta pedido y mensaje en una transacción; false si otra petición ganó la clave (índice único).</summary>
    Task<bool> CrearAsync(Pedido pedido, MensajeSalida mensaje, CancellationToken cancelacion);

    /// <summary>Guarda los cambios del pedido y, si hay, su mensaje; false si otra petición lo cambió antes (se descarta lo leído).</summary>
    Task<bool> GuardarAsync(Pedido pedido, MensajeSalida? mensaje, CancellationToken cancelacion);
}

public sealed record CrearPedidoComando(Guid UsuarioId, string? ClaveIdempotencia, CrearPedidoSolicitud Solicitud) : ICommand<ResultadoCasoDeUso<ResultadoCrearPedido>>;

public sealed record ObtenerPedidoQuery(Guid UsuarioId, Guid PedidoId) : IQuery<ResultadoCasoDeUso<PedidoDto>>;

public sealed record ListarPedidosQuery(Guid UsuarioId, int? Pagina, int? Tamano) : IQuery<ResultadoCasoDeUso<PaginaPedidosDto>>;

/// <summary>Cobro confirmado por la pasarela sobre una sesión; viaja con el comando para guardarse en la misma transacción.</summary>
public sealed record CobroSesion(string SesionId, string? Moneda, string? PaymentIntentId);

public enum ResultadoPago { Marcado, YaEstabaPagado, ImporteDistinto, NoPagable }

public sealed record ResultadoMarcarPago(ResultadoPago Resultado, PedidoDto Pedido);

/// <summary>Interno, para HU-29: marca pagado solo si el importe cobrado es el total del pedido y escribe <c>pedido.pagado</c>.</summary>
public sealed record MarcarPedidoPagadoComando(Guid PedidoId, long? ImporteCobradoCentavos, CobroSesion? Cobro = null)
    : ICommand<ResultadoCasoDeUso<ResultadoMarcarPago>>;

/// <summary>Interno, para HU-29 (RF-008): refresca montos de un pedido pendiente con precios y envío vigentes.</summary>
public sealed record RecalcularPedidoPendienteComando(Guid PedidoId) : ICommand<ResultadoCasoDeUso<PedidoDto>>;

public sealed class ValidadorCrearPedido(OpcionesCarrito opciones) : IValidadorSolicitud<CrearPedidoComando>
{
    public const int MaxClave = 64;

    public IReadOnlyList<ErrorCampo> Validar(CrearPedidoComando c)
    {
        var errores = new List<ErrorCampo>();
        if (string.IsNullOrWhiteSpace(c.ClaveIdempotencia)) errores.Add(new ErrorCampo("Idempotency-Key", "La cabecera Idempotency-Key es obligatoria."));
        else if (c.ClaveIdempotencia.Length > MaxClave) errores.Add(new ErrorCampo("Idempotency-Key", $"La clave de idempotencia admite como máximo {MaxClave} caracteres."));

        var d = c.Solicitud.Domicilio;
        if (d is null) errores.Add(new ErrorCampo("domicilio", "El domicilio es obligatorio."));
        else
        {
            Texto(errores, "destinatario", d.Destinatario, 120);
            Texto(errores, "telefono", d.Telefono, 20);
            Texto(errores, "calle", d.Calle, 200);
            Texto(errores, "ciudad", d.Ciudad, 100);
            Texto(errores, "estado", d.Estado, 60);
            if (d.CodigoPostal is null || !ValidadorCotizarEnvio.CincoDigitos().IsMatch(d.CodigoPostal))
                errores.Add(new ErrorCampo("domicilio.codigoPostal", "El código postal debe tener cinco dígitos."));
        }

        var metodo = c.Solicitud.MetodoEnvioId;
        if (string.IsNullOrWhiteSpace(metodo)) errores.Add(new ErrorCampo("metodoEnvioId", "El método de envío es obligatorio."));
        else if (metodo.Length > 60) errores.Add(new ErrorCampo("metodoEnvioId", "El método de envío admite como máximo 60 caracteres."));

        var codigo = c.Solicitud.CodigoCreadora;
        if (!string.IsNullOrWhiteSpace(codigo) && CodigoCreadora.Normalizar(codigo) is null) errores.Add(new ErrorCampo("codigoCreadora", MensajesCodigoCreadora.Formato));

        var lineas = c.Solicitud.Lineas;
        if (lineas is null || lineas.Count == 0) errores.Add(new ErrorCampo("lineas", "Se necesita al menos una línea."));
        else if (lineas.Count > opciones.MaxLineas) errores.Add(new ErrorCampo("lineas", $"No se pueden pedir más de {opciones.MaxLineas} líneas."));
        else
        {
            for (var i = 0; i < lineas.Count; i++)
            {
                var l = lineas[i];
                if (l is null || string.IsNullOrWhiteSpace(l.DisenoSlug)) errores.Add(new ErrorCampo($"lineas[{i}].disenoSlug", "El diseño es obligatorio."));
                else if (l.Cantidad < 1 || l.Cantidad > opciones.MaxCantidad)
                    errores.Add(new ErrorCampo($"lineas[{i}].cantidad", $"La cantidad debe estar entre 1 y {opciones.MaxCantidad}."));
            }
        }

        return errores;
    }

    private static void Texto(List<ErrorCampo> errores, string campo, string? valor, int max)
    {
        if (string.IsNullOrWhiteSpace(valor)) errores.Add(new ErrorCampo($"domicilio.{campo}", "Este dato es obligatorio."));
        else if (valor.Trim().Length > max) errores.Add(new ErrorCampo($"domicilio.{campo}", $"Admite como máximo {max} caracteres."));
    }
}

public sealed class ValidadorListarPedidos : IValidadorSolicitud<ListarPedidosQuery>
{
    public const int TamanoPorOmision = 10;
    public const int TamanoMaximo = 50;

    public IReadOnlyList<ErrorCampo> Validar(ListarPedidosQuery q)
    {
        var e = new List<ErrorCampo>();
        if (q.Pagina is < 1) e.Add(new ErrorCampo("pagina", "La página debe ser 1 o mayor."));
        if (q.Tamano is < 1 or > TamanoMaximo) e.Add(new ErrorCampo("tamano", $"El tamaño debe estar entre 1 y {TamanoMaximo}."));
        return e;
    }
}

/// <summary>Línea ya resuelta contra el catálogo: slug normalizado y ids.</summary>
internal sealed record LineaResuelta(string Slug, Guid DisenoId, Guid VarianteId, int Cantidad);

internal sealed record PedidoCotizado(IReadOnlyList<LineaNuevaPedido> Lineas, EnvioPedido Envio);

/// <summary>Cálculo común de crear y recalcular: precios del motor de HU-20 y envío recotizado con HU-26 (el cliente nunca manda montos).</summary>
internal static class CalculoPedido
{
    public static async Task<(PedidoCotizado? Valor, ErrorUniforme? Error)> CalcularAsync(
        IRepositorioCarritos catalogo, ICalculadoraPrecios precios, ManejadorCotizarEnvio cotizador, string correlacion,
        IReadOnlyList<LineaResuelta> lineas, string ciudad, string codigoPostal, string estado, string metodoEnvioId, CancellationToken cancelacion)
    {
        var calculo = await precios.PrepararAsync(cancelacion);
        if (calculo is null) return (null, ErrorUniforme.TipoCambioNoDisponible(correlacion));

        var detalles = (await catalogo.DetallarAsync([.. lineas.Select(l => (l.DisenoId, l.VarianteId))], cancelacion)).ToDictionary(d => (d.DisenoId, d.VarianteId));
        var nuevas = new List<LineaNuevaPedido>();
        for (var i = 0; i < lineas.Count; i++)
        {
            var l = lineas[i];
            if (!detalles.TryGetValue((l.DisenoId, l.VarianteId), out var d) || !d.Disponible)
                return (null, ErrorUniforme.DeValidacion([new ErrorCampo($"lineas[{i}].varianteId", "La línea ya no está disponible.")], correlacion));
            nuevas.Add(new LineaNuevaPedido(l.DisenoId, l.VarianteId, l.Cantidad, calculo.Calcular(d.CostoBaseUsd).PrecioFinalMxn));
        }

        var cotizacion = await cotizador.Handle(new CotizarEnvioComando(new CotizarEnvioSolicitud
        {
            Domicilio = new DomicilioEnvioSolicitud(ciudad, codigoPostal, estado),
            Lineas = [.. lineas.Select(l => new LineaCotizarSolicitud(l.Slug, l.VarianteId, l.Cantidad))]
        }), cancelacion);
        if (!cotizacion.EsExito) return (null, cotizacion.Error);

        var metodo = cotizacion.Valor!.FirstOrDefault(m => m.Id == metodoEnvioId);
        if (metodo is null)
            return (null, ErrorUniforme.DeValidacion([new ErrorCampo("metodoEnvioId", "Ese método de envío ya no está disponible; vuelve a cotizar.")], correlacion));
        return (new PedidoCotizado(nuevas, new EnvioPedido(metodo.Id, metodo.Nombre, metodo.DiasMinimos, metodo.DiasMaximos, metodo.CostoMxn)), null);
    }

    public static async Task<PedidoDto> ADtoAsync(Pedido p, IRepositorioCarritos catalogo, CancellationToken cancelacion)
    {
        // Nombre, color y talla salen del catálogo vigente: la línea solo guarda ids y precio.
        var detalles = (await catalogo.DetallarAsync([.. p.Lineas.Select(l => (l.DisenoId, l.VarianteId))], cancelacion)).ToDictionary(d => (d.DisenoId, d.VarianteId));
        return new PedidoDto(
            p.Id, p.Estado.ToString(),
            [.. p.Lineas.Select(l =>
            {
                var d = detalles[(l.DisenoId, l.VarianteId)];
                return new LineaPedidoDto(d.DisenoSlug, d.DisenoNombre, l.VarianteId, d.Color, d.Talla, l.Cantidad, l.PrecioUnitarioMxn);
            })],
            p.SubtotalMxn, p.EnvioMxn, p.TotalMxn,
            new DomicilioSolicitud(p.DestinatarioNombre, p.Telefono, p.Calle, p.Ciudad, p.EstadoDomicilio, p.CodigoPostal),
            p.MetodoEnvioNombre, p.CreadoUtc, p.PagadoUtc, p.CodigoCreadora,
            [.. p.Seguimientos.OrderBy(s => s.EnviadoUtc).ThenBy(s => s.EnvioIdExterno, StringComparer.Ordinal)
                .Select(s => new SeguimientoEnvioDto(s.Transportista, s.Numero, s.UrlRastreo, s.EnviadoUtc))]);
    }

    public static string Carga(Pedido p) => JsonSerializer.Serialize(new { pedidoId = p.Id, usuarioId = p.UsuarioId });
}

public sealed class ManejadorCrearPedido(
    IRepositorioPedidos pedidos, IRepositorioCarritos catalogo, ICalculadoraPrecios precios, ManejadorCotizarEnvio cotizador,
    IRepositorioCodigosCreadora codigos, OpcionesCarrito opciones, TimeProvider reloj, IContextoEjecucion contexto)
    : ICommandHandler<CrearPedidoComando, ResultadoCasoDeUso<ResultadoCrearPedido>>
{
    public async ValueTask<ResultadoCasoDeUso<ResultadoCrearPedido>> Handle(CrearPedidoComando c, CancellationToken cancelacion)
    {
        var clave = c.ClaveIdempotencia!;
        var s = c.Solicitud;
        var d = s.Domicilio!;
        var domicilio = new DomicilioPedido(d.Destinatario!.Trim(), d.Telefono!.Trim(), d.Calle!.Trim(), d.Ciudad!.Trim(), d.Estado!.Trim(), d.CodigoPostal!);

        // 1. Catálogo: misma resolución y mismos motivos que el carrito; la pareja repetida suma cantidades.
        var resueltas = new List<LineaResuelta>();
        for (var i = 0; i < s.Lineas!.Count; i++)
        {
            var l = s.Lineas[i];
            var slug = MotivosLinea.Normalizar(l.DisenoSlug!);
            var resolucion = await catalogo.ResolverAsync(slug, l.VarianteId, cancelacion);
            if (MotivosLinea.Rechazo(resolucion) is var (campo, _, texto))
                return Fallo(ErrorUniforme.DeValidacion([new ErrorCampo($"lineas[{i}].{campo}", texto)], contexto.IdCorrelacion));
            resueltas.Add(new LineaResuelta(slug, resolucion.DisenoId!.Value, l.VarianteId, l.Cantidad));
        }

        var lineas = resueltas.GroupBy(l => (l.DisenoId, l.VarianteId))
            .Select(g => new LineaResuelta(g.First().Slug, g.Key.DisenoId, g.Key.VarianteId, g.Sum(x => x.Cantidad)))
            .OrderBy(l => l.Slug, StringComparer.Ordinal).ThenBy(l => l.VarianteId).ToList();
        if (lineas.Any(l => l.Cantidad > opciones.MaxCantidad))
            return Fallo(ErrorUniforme.DeValidacion([new ErrorCampo("lineas", $"La cantidad total de una misma variante no puede pasar de {opciones.MaxCantidad}.")], contexto.IdCorrelacion));

        // 2. Idempotencia por (usuaria, clave): una repetición no recalcula nada.
        var codigo = CodigoCreadora.Normalizar(s.CodigoCreadora); // el validador ya rechazó los mal formados
        var huella = Huella(lineas, domicilio, s.MetodoEnvioId!.Trim(), codigo);
        if (await pedidos.ObtenerPorClaveAsync(c.UsuarioId, clave, cancelacion) is { } existente) return await Repetido(existente, huella, cancelacion);

        // 3. Montos del servidor.
        var (calculo, error) = await CalculoPedido.CalcularAsync(catalogo, precios, cotizador, contexto.IdCorrelacion, lineas,
            domicilio.Ciudad, domicilio.CodigoPostal, domicilio.Estado, s.MetodoEnvioId!.Trim(), cancelacion);
        if (error is not null) return Fallo(error);

        // Después de cotizar: un pedido inválido a propósito no sirve para averiguar si un código existe.
        if (codigo is not null && !await codigos.EstaDisponibleAsync(codigo, cancelacion))
            return Fallo(ErrorUniforme.DeValidacion([new ErrorCampo("codigoCreadora", MensajesCodigoCreadora.NoDisponible)], contexto.IdCorrelacion));

        // 4. Pedido y mensaje en una sola transacción; si otra petición ganó la clave, se devuelve su pedido.
        var ahora = reloj.GetUtcNow();
        var pedido = Pedido.Crear(c.UsuarioId, clave, huella, calculo!.Lineas, calculo.Envio, domicilio, ahora, codigo);
        var mensaje = MensajeSalida.Crear(MensajeSalida.PedidoCreado, CalculoPedido.Carga(pedido), ahora);
        if (!await pedidos.CrearAsync(pedido, mensaje, cancelacion))
        {
            var ganador = await pedidos.ObtenerPorClaveAsync(c.UsuarioId, clave, cancelacion);
            return ganador is null ? Fallo(ErrorUniforme.Conflicto("El pedido cambió al mismo tiempo desde otra solicitud. Vuelve a intentarlo.", contexto.IdCorrelacion))
                : await Repetido(ganador, huella, cancelacion);
        }

        await catalogo.VaciarAsync(c.UsuarioId, cancelacion); // solo la primera creación vacía el carrito
        return ResultadoCasoDeUso<ResultadoCrearPedido>.Exito(new ResultadoCrearPedido(await CalculoPedido.ADtoAsync(pedido, catalogo, cancelacion), true));
    }

    private async Task<ResultadoCasoDeUso<ResultadoCrearPedido>> Repetido(Pedido existente, string huella, CancellationToken cancelacion) =>
        existente.HuellaCuerpo == huella
            ? ResultadoCasoDeUso<ResultadoCrearPedido>.Exito(new ResultadoCrearPedido(await CalculoPedido.ADtoAsync(existente, catalogo, cancelacion), false))
            : Fallo(ErrorUniforme.Conflicto("Esa clave de idempotencia ya se usó con otro contenido.", contexto.IdCorrelacion));

    /// <summary>SHA-256 del cuerpo normalizado (slug en minúsculas, líneas ordenadas y fusionadas, textos recortados).</summary>
    private static string Huella(IReadOnlyList<LineaResuelta> lineas, DomicilioPedido d, string metodo, string? codigo)
    {
        var texto = string.Join('\n', [
            metodo, d.Destinatario, d.Telefono, d.Calle, d.Ciudad, d.Estado, d.CodigoPostal,
            .. lineas.Select(l => $"{l.Slug}|{l.VarianteId:N}|{l.Cantidad}"),
            // Solo si hay código: sin él el texto es el de siempre y los reintentos anteriores siguen valiendo.
            .. codigo is null ? Array.Empty<string>() : [$"creadora={codigo}"]]);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texto)));
    }

    private static ResultadoCasoDeUso<ResultadoCrearPedido> Fallo(ErrorUniforme e) => ResultadoCasoDeUso<ResultadoCrearPedido>.Fallo(e);
}

public sealed class ManejadorObtenerPedido(IRepositorioPedidos pedidos, IRepositorioCarritos catalogo, IContextoEjecucion contexto)
    : IQueryHandler<ObtenerPedidoQuery, ResultadoCasoDeUso<PedidoDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PedidoDto>> Handle(ObtenerPedidoQuery q, CancellationToken cancelacion)
    {
        // Un pedido ajeno es indistinguible de uno inexistente (404).
        var pedido = await pedidos.ObtenerAsync(q.UsuarioId, q.PedidoId, cancelacion);
        return pedido is null
            ? ResultadoCasoDeUso<PedidoDto>.Fallo(ErrorUniforme.NoEncontrado("No existe ese pedido.", contexto.IdCorrelacion))
            : ResultadoCasoDeUso<PedidoDto>.Exito(await CalculoPedido.ADtoAsync(pedido, catalogo, cancelacion));
    }
}

public sealed class ManejadorListarPedidos(IRepositorioPedidos pedidos)
    : IQueryHandler<ListarPedidosQuery, ResultadoCasoDeUso<PaginaPedidosDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PaginaPedidosDto>> Handle(ListarPedidosQuery q, CancellationToken cancelacion)
    {
        var pagina = q.Pagina ?? 1;
        var tamano = q.Tamano ?? ValidadorListarPedidos.TamanoPorOmision;
        var (lista, total) = await pedidos.ListarAsync(q.UsuarioId, pagina, tamano, cancelacion);
        return ResultadoCasoDeUso<PaginaPedidosDto>.Exito(new PaginaPedidosDto(
            [.. lista.Select(p => new PedidoResumenDto(p.Id, p.CreadoUtc, p.Estado.ToString(), p.TotalMxn, p.Lineas.Count, p.Lineas.Sum(l => l.Cantidad)))],
            pagina, tamano, total));
    }
}

public sealed class ManejadorMarcarPedidoPagado(
    IRepositorioPedidos pedidos, IRepositorioPagos pagos, IRepositorioCarritos catalogo, TimeProvider reloj, IContextoEjecucion contexto)
    : ICommandHandler<MarcarPedidoPagadoComando, ResultadoCasoDeUso<ResultadoMarcarPago>>
{
    private const int Intentos = 3;

    public async ValueTask<ResultadoCasoDeUso<ResultadoMarcarPago>> Handle(MarcarPedidoPagadoComando c, CancellationToken cancelacion)
    {
        for (var vuelta = 0; vuelta < Intentos; vuelta++)
        {
            // Cada vuelta relee pedido e intento: tras un conflicto lo leído antes ya no vale.
            var pedido = await pedidos.ObtenerPorIdAsync(c.PedidoId, cancelacion);
            if (pedido is null) return ResultadoCasoDeUso<ResultadoMarcarPago>.Fallo(ErrorUniforme.NoEncontrado("No existe ese pedido.", contexto.IdCorrelacion));
            var intento = c.Cobro is null ? null : await pagos.ObtenerPorSesionAsync(c.Cobro.SesionId, cancelacion);
            if (intento?.Estado == EstadoIntento.Pagado) return await Resultado(ResultadoPago.YaEstabaPagado, pedido, cancelacion); // la misma sesión ya registrada

            // El importe se compara sobre el mismo objeto que se guarda; TotalMxn es token de concurrencia.
            var resultado = pedido.Estado switch
            {
                EstadoPedido.Cancelado or EstadoPedido.Reembolsado => ResultadoPago.NoPagable,
                not EstadoPedido.PendientePago => ResultadoPago.YaEstabaPagado,
                _ => c.ImporteCobradoCentavos == pedido.TotalMxn * 100 && (c.Cobro is null || string.Equals(c.Cobro.Moneda, "mxn", StringComparison.OrdinalIgnoreCase))
                    ? ResultadoPago.Marcado : ResultadoPago.ImporteDistinto
            };
            AlertaPago? alerta = resultado switch
            {
                ResultadoPago.ImporteDistinto => AlertaPago.ImporteDistinto,
                ResultadoPago.YaEstabaPagado => AlertaPago.PagoDuplicado,
                ResultadoPago.NoPagable => AlertaPago.PedidoNoPagable,
                _ => null
            };
            var ahora = reloj.GetUtcNow();
            intento?.RegistrarCobro(c.ImporteCobradoCentavos, c.Cobro!.Moneda, c.Cobro.PaymentIntentId, alerta, ahora);

            bool guardado;
            if (resultado == ResultadoPago.Marcado)
            {
                pedido.MarcarPagado(ahora);
                // Una sola transacción: el repositorio guarda pedido, mensaje y el intento cargado en la misma unidad de trabajo.
                guardado = await pedidos.GuardarAsync(pedido, MensajeSalida.Crear(MensajeSalida.PedidoPagado, CalculoPedido.Carga(pedido), ahora), cancelacion);
            }
            else
            {
                guardado = intento is null || await pagos.GuardarAsync(intento, cancelacion);
            }

            if (guardado) return await Resultado(resultado, pedido, cancelacion);
        }

        return ResultadoCasoDeUso<ResultadoMarcarPago>.Fallo(ErrorUniforme.Conflicto("El pedido cambió al mismo tiempo desde otra solicitud. Vuelve a intentarlo.", contexto.IdCorrelacion));
    }

    private async Task<ResultadoCasoDeUso<ResultadoMarcarPago>> Resultado(ResultadoPago r, Pedido p, CancellationToken cancelacion) =>
        ResultadoCasoDeUso<ResultadoMarcarPago>.Exito(new(r, await CalculoPedido.ADtoAsync(p, catalogo, cancelacion)));
}

public sealed class ManejadorRecalcularPedidoPendiente(
    IRepositorioPedidos pedidos, IRepositorioCarritos catalogo, ICalculadoraPrecios precios, ManejadorCotizarEnvio cotizador,
    TimeProvider reloj, IContextoEjecucion contexto)
    : ICommandHandler<RecalcularPedidoPendienteComando, ResultadoCasoDeUso<PedidoDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PedidoDto>> Handle(RecalcularPedidoPendienteComando c, CancellationToken cancelacion)
    {
        var pedido = await pedidos.ObtenerPorIdAsync(c.PedidoId, cancelacion);
        if (pedido is null) return ResultadoCasoDeUso<PedidoDto>.Fallo(ErrorUniforme.NoEncontrado("No existe ese pedido.", contexto.IdCorrelacion));
        if (pedido.Estado != EstadoPedido.PendientePago)
            return ResultadoCasoDeUso<PedidoDto>.Fallo(ErrorUniforme.Conflicto("El pedido ya no está pendiente de pago: sus montos están congelados.", contexto.IdCorrelacion));

        var (calculo, error) = await CotizarAsync(pedido, cancelacion);
        if (error is not null) return ResultadoCasoDeUso<PedidoDto>.Fallo(error);

        try
        {
            pedido.Refrescar(calculo!.Lineas, calculo.Envio, reloj.GetUtcNow());
        }
        catch (ReglaDeNegocioException e)
        {
            return ResultadoCasoDeUso<PedidoDto>.Fallo(ErrorUniforme.Conflicto(e.Message, contexto.IdCorrelacion));
        }

        // Si otra petición lo pagó mientras tanto, el token de concurrencia sobre el estado impide guardar montos nuevos.
        if (!await pedidos.GuardarAsync(pedido, null, cancelacion))
            return ResultadoCasoDeUso<PedidoDto>.Fallo(ErrorUniforme.Conflicto("El pedido cambió al mismo tiempo desde otra solicitud. Vuelve a intentarlo.", contexto.IdCorrelacion));
        return ResultadoCasoDeUso<PedidoDto>.Exito(await CalculoPedido.ADtoAsync(pedido, catalogo, cancelacion));
    }

    /// <summary>Precios y envío vigentes del pedido, sin tocarlo ni guardar: lo usa también el inicio del pago (HU-29).</summary>
    internal async Task<(PedidoCotizado? Valor, ErrorUniforme? Error)> CotizarAsync(Pedido pedido, CancellationToken cancelacion)
    {
        var slugs = (await catalogo.DetallarAsync([.. pedido.Lineas.Select(l => (l.DisenoId, l.VarianteId))], cancelacion)).ToDictionary(d => (d.DisenoId, d.VarianteId), d => d.DisenoSlug);
        var lineas = pedido.Lineas.Select(l => new LineaResuelta(slugs[(l.DisenoId, l.VarianteId)], l.DisenoId, l.VarianteId, l.Cantidad)).ToList();
        return await CalculoPedido.CalcularAsync(catalogo, precios, cotizador, contexto.IdCorrelacion, lineas,
            pedido.Ciudad, pedido.CodigoPostal, pedido.EstadoDomicilio, pedido.MetodoEnvioId, cancelacion);
    }
}
