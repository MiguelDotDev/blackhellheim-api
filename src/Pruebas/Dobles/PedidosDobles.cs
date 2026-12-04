using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Pedidos;

namespace BlackHellHeim.Pruebas.Dobles;

/// <summary>Repositorio de pedidos en memoria con el mismo contrato que el de SQL Server (clave única por usuaria, mensajes en el mismo paso).</summary>
public sealed class RepositorioPedidosEnMemoria : IRepositorioPedidos
{
    public List<Pedido> Pedidos { get; } = [];
    public List<MensajeSalida> Mensajes { get; } = [];

    /// <summary>Pedido que «otra petición» inserta justo antes de la nuestra: la creación pierde la carrera.</summary>
    public Pedido? Rival { get; set; }

    /// <summary>Cuántos guardados siguientes responden «otra petición lo cambió antes».</summary>
    public int ConflictosPendientes { get; set; }

    public Task<Pedido?> ObtenerAsync(Guid usuarioId, Guid pedidoId, CancellationToken cancelacion) =>
        Task.FromResult(Pedidos.FirstOrDefault(p => p.Id == pedidoId && p.UsuarioId == usuarioId));

    public Task<(IReadOnlyList<Pedido> Pedidos, int Total)> ListarAsync(Guid usuarioId, int pagina, int tamano, CancellationToken cancelacion) =>
        Paginar(Pedidos.Where(p => p.UsuarioId == usuarioId), pagina, tamano);

    public Task<(IReadOnlyList<Pedido> Pedidos, int Total)> ListarTodosAsync(IReadOnlyCollection<EstadoPedido>? estados, string? codigo, int pagina, int tamano, CancellationToken cancelacion) =>
        Paginar(Pedidos.Where(p => (estados is null || estados.Contains(p.Estado)) && (codigo is null || p.CodigoCreadora == codigo)), pagina, tamano);

    public Task<IReadOnlyList<TotalPedidos>> TotalizarAsync(CancellationToken cancelacion) =>
        Task.FromResult<IReadOnlyList<TotalPedidos>>([.. Pedidos.GroupBy(p => (p.CodigoCreadora, p.Estado))
            .Select(g => new TotalPedidos(g.Key.CodigoCreadora, g.Key.Estado, g.Count(), g.Sum(p => p.TotalMxn)))]);

    private static Task<(IReadOnlyList<Pedido> Pedidos, int Total)> Paginar(IEnumerable<Pedido> consulta, int pagina, int tamano)
    {
        var todos = consulta.OrderByDescending(p => p.CreadoUtc).ThenByDescending(p => p.Id).ToList();
        IReadOnlyList<Pedido> lista = [.. todos.Skip((int)Math.Min((long)(pagina - 1) * tamano, todos.Count)).Take(tamano)];
        return Task.FromResult((lista, todos.Count));
    }

    public Task<Pedido?> ObtenerPorIdAsync(Guid pedidoId, CancellationToken cancelacion) => Task.FromResult(Pedidos.FirstOrDefault(p => p.Id == pedidoId));

    public Task<Pedido?> ObtenerPorClaveAsync(Guid usuarioId, string clave, CancellationToken cancelacion) =>
        Task.FromResult(Pedidos.FirstOrDefault(p => p.UsuarioId == usuarioId && p.ClaveIdempotencia == clave));

    public Task<bool> CrearAsync(Pedido pedido, MensajeSalida mensaje, CancellationToken cancelacion)
    {
        if (Rival is not null)
        {
            Pedidos.Add(Rival);
            Rival = null;
        }

        if (Pedidos.Any(p => p.UsuarioId == pedido.UsuarioId && p.ClaveIdempotencia == pedido.ClaveIdempotencia)) return Task.FromResult(false);
        Pedidos.Add(pedido);
        Mensajes.Add(mensaje);
        return Task.FromResult(true);
    }

    public Task<bool> GuardarAsync(Pedido pedido, MensajeSalida? mensaje, CancellationToken cancelacion)
    {
        if (ConflictosPendientes > 0)
        {
            ConflictosPendientes--;
            if (mensaje is not null) Mensajes.Add(mensaje); // la petición rival ya escribió el suyo; la nuestra no
            return Task.FromResult(false);
        }

        if (mensaje is not null) Mensajes.Add(mensaje);
        return Task.FromResult(true);
    }
}
