using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Creadoras;
using BlackHellHeim.Dominio.Creadoras;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;
using Mediator;

namespace BlackHellHeim.Aplicacion.Pedidos;

/// <summary>Elemento del listado de administración (HU-38): sin datos personales; <c>ClienteId</c> solo permite agrupar.</summary>
public sealed record PedidoAdminResumenDto(Guid Id, Guid ClienteId, DateTimeOffset CreadoUtc, string Estado, decimal TotalMxn, int Piezas, string? CodigoCreadora);

public sealed record PaginaPedidosAdminDto(IReadOnlyList<PedidoAdminResumenDto> Elementos, int Pagina, int Tamano, int Total);

public sealed record PedidoAdminDto(
    Guid Id, Guid ClienteId, DateTimeOffset CreadoUtc, string Estado, decimal TotalMxn, int Piezas, string? CodigoCreadora,
    IReadOnlyList<LineaPedidoDto> Lineas, decimal SubtotalMxn, decimal EnvioMxn, string MetodoEnvioNombre, DomicilioSolicitud Domicilio,
    DateTimeOffset? PagadoUtc, DateTimeOffset ActualizadoUtc);

public sealed record VentasCodigoDto(string Codigo, string NombreCreadora, bool Activo, int PedidosEntregados, decimal TotalEntregadoMxn, int Compras, decimal TotalComprasMxn);

public sealed record VentasDto(int PedidosEntregados, decimal TotalEntregadoMxn, IReadOnlyList<VentasCodigoDto> PorCodigo);

public sealed record ListarPedidosAdminQuery(int? Pagina, int? Tamano, string? Estado, string? Codigo, bool? SoloCompras) : IQuery<ResultadoCasoDeUso<PaginaPedidosAdminDto>>;

public sealed record ObtenerPedidoAdminQuery(Guid PedidoId) : IQuery<ResultadoCasoDeUso<PedidoAdminDto>>;

public sealed record EntregarPedidoComando(Guid PedidoId) : ICommand<ResultadoCasoDeUso<PedidoAdminDto>>;

public sealed record ObtenerVentasQuery : IQuery<ResultadoCasoDeUso<VentasDto>>;

/// <summary>Criterios de conteo (spec 038): venta es «Entregado» (constitución IX); compra es todo cobro no revertido.</summary>
internal static class CriteriosVenta
{
    public const EstadoPedido Venta = EstadoPedido.Entregado;
    public static readonly EstadoPedido[] Compra = [EstadoPedido.Pagado, EstadoPedido.EnProduccion, EstadoPedido.Enviado, EstadoPedido.Entregado];
}

public sealed class ValidadorListarPedidosAdmin : IValidadorSolicitud<ListarPedidosAdminQuery>
{
    public IReadOnlyList<ErrorCampo> Validar(ListarPedidosAdminQuery q)
    {
        var e = new List<ErrorCampo>(new ValidadorListarPedidos().Validar(new ListarPedidosQuery(Guid.Empty, q.Pagina, q.Tamano)));
        // Por nombre exacto: Enum.Parse aceptaría números.
        if (q.Estado is not null && !Enum.GetNames<EstadoPedido>().Contains(q.Estado, StringComparer.Ordinal))
            e.Add(new ErrorCampo("estado", $"El estado debe ser uno de: {string.Join(", ", Enum.GetNames<EstadoPedido>())}."));
        if (q.Codigo is not null && CodigoCreadora.Normalizar(q.Codigo) is null) e.Add(new ErrorCampo("codigo", MensajesCodigoCreadora.Formato));
        return e;
    }
}

internal static class PedidosAdmin
{
    public static async Task<PedidoAdminDto> ADetalleAsync(Pedido p, IRepositorioCarritos catalogo, CancellationToken cancelacion)
    {
        var d = await CalculoPedido.ADtoAsync(p, catalogo, cancelacion);
        return new PedidoAdminDto(p.Id, p.UsuarioId, p.CreadoUtc, d.Estado, p.TotalMxn, p.Lineas.Sum(l => l.Cantidad), p.CodigoCreadora,
            d.Lineas, p.SubtotalMxn, p.EnvioMxn, p.MetodoEnvioNombre, d.Domicilio, p.PagadoUtc, p.ActualizadoUtc);
    }

    public static ResultadoCasoDeUso<PedidoAdminDto> NoExiste(string correlacion) =>
        ResultadoCasoDeUso<PedidoAdminDto>.Fallo(ErrorUniforme.NoEncontrado("No existe ese pedido.", correlacion));
}

public sealed class ManejadorListarPedidosAdmin(IRepositorioPedidos pedidos) : IQueryHandler<ListarPedidosAdminQuery, ResultadoCasoDeUso<PaginaPedidosAdminDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PaginaPedidosAdminDto>> Handle(ListarPedidosAdminQuery q, CancellationToken cancelacion)
    {
        var pagina = q.Pagina ?? 1;
        var tamano = q.Tamano ?? ValidadorListarPedidos.TamanoPorOmision;
        EstadoPedido[]? estados = q.Estado is null ? null : [Enum.Parse<EstadoPedido>(q.Estado)];
        if (q.SoloCompras == true) estados = estados is null ? CriteriosVenta.Compra : [.. estados.Intersect(CriteriosVenta.Compra)];
        var (lista, total) = await pedidos.ListarTodosAsync(estados, CodigoCreadora.Normalizar(q.Codigo), pagina, tamano, cancelacion);
        return ResultadoCasoDeUso<PaginaPedidosAdminDto>.Exito(new PaginaPedidosAdminDto(
            [.. lista.Select(p => new PedidoAdminResumenDto(p.Id, p.UsuarioId, p.CreadoUtc, p.Estado.ToString(), p.TotalMxn, p.Lineas.Sum(l => l.Cantidad), p.CodigoCreadora))],
            pagina, tamano, total));
    }
}

public sealed class ManejadorObtenerPedidoAdmin(IRepositorioPedidos pedidos, IRepositorioCarritos catalogo, IContextoEjecucion contexto)
    : IQueryHandler<ObtenerPedidoAdminQuery, ResultadoCasoDeUso<PedidoAdminDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PedidoAdminDto>> Handle(ObtenerPedidoAdminQuery q, CancellationToken cancelacion) =>
        await pedidos.ObtenerPorIdAsync(q.PedidoId, cancelacion) is { } p
            ? ResultadoCasoDeUso<PedidoAdminDto>.Exito(await PedidosAdmin.ADetalleAsync(p, catalogo, cancelacion))
            : PedidosAdmin.NoExiste(contexto.IdCorrelacion);
}

public sealed class ManejadorEntregarPedido(IRepositorioPedidos pedidos, IRepositorioCarritos catalogo, TimeProvider reloj, IContextoEjecucion contexto)
    : ICommandHandler<EntregarPedidoComando, ResultadoCasoDeUso<PedidoAdminDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PedidoAdminDto>> Handle(EntregarPedidoComando c, CancellationToken cancelacion)
    {
        if (await pedidos.ObtenerPorIdAsync(c.PedidoId, cancelacion) is not { } pedido) return PedidosAdmin.NoExiste(contexto.IdCorrelacion);
        var anterior = pedido.Estado;
        try
        {
            pedido.Entregar(reloj.GetUtcNow());
        }
        catch (ReglaDeNegocioException e)
        {
            return ResultadoCasoDeUso<PedidoAdminDto>.Fallo(new ErrorUniforme(TipoError.Conflicto, e.Codigo,
                $"Solo se puede marcar como entregado un pedido en estado Enviado; este está en {anterior}.", null, contexto.IdCorrelacion));
        }

        // Estado es token de concurrencia: de dos entregas simultáneas solo una guarda.
        if (!await pedidos.GuardarAsync(pedido, null, cancelacion))
            return ResultadoCasoDeUso<PedidoAdminDto>.Fallo(ErrorUniforme.Conflicto("El pedido cambió al mismo tiempo desde otra solicitud. Vuelve a consultarlo.", contexto.IdCorrelacion));
        return ResultadoCasoDeUso<PedidoAdminDto>.Exito(await PedidosAdmin.ADetalleAsync(pedido, catalogo, cancelacion));
    }
}

public sealed class ManejadorObtenerVentas(IRepositorioPedidos pedidos, IRepositorioCodigosCreadora codigos)
    : IQueryHandler<ObtenerVentasQuery, ResultadoCasoDeUso<VentasDto>>
{
    public async ValueTask<ResultadoCasoDeUso<VentasDto>> Handle(ObtenerVentasQuery q, CancellationToken cancelacion)
    {
        // Una sola consulta de sumas: el global y cada código salen de la misma foto.
        var totales = await pedidos.TotalizarAsync(cancelacion);
        var ventas = totales.Where(t => t.Estado == CriteriosVenta.Venta).ToList();
        var porCodigo = (await codigos.ListarTodosAsync(cancelacion)).Select(c =>
        {
            var suyas = ventas.Where(t => t.CodigoCreadora == c.Codigo).ToList();
            var compras = totales.Where(t => t.CodigoCreadora == c.Codigo && CriteriosVenta.Compra.Contains(t.Estado)).ToList();
            return new VentasCodigoDto(c.Codigo, c.NombreCreadora, c.Activo,
                suyas.Sum(t => t.Pedidos), suyas.Sum(t => t.TotalMxn), compras.Sum(t => t.Pedidos), compras.Sum(t => t.TotalMxn));
        }).ToList();
        return ResultadoCasoDeUso<VentasDto>.Exito(new VentasDto(ventas.Sum(t => t.Pedidos), ventas.Sum(t => t.TotalMxn), porCodigo));
    }
}
