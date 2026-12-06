using BlackHellHeim.Aplicacion.Notificaciones;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlackHellHeim.Infraestructura.Pedidos;

public sealed class RepositorioPedidos(ContextoBlackHellHeim contexto, IAvisoCambioPedido avisos, ILogger<RepositorioPedidos> registro) : IRepositorioPedidos
{
    public Task<Pedido?> ObtenerAsync(Guid usuarioId, Guid pedidoId, CancellationToken cancelacion) =>
        contexto.Pedidos.Include(p => p.Lineas).Include(p => p.Seguimientos).AsSplitQuery().FirstOrDefaultAsync(p => p.Id == pedidoId && p.UsuarioId == usuarioId, cancelacion);

    public Task<(IReadOnlyList<Pedido> Pedidos, int Total)> ListarAsync(Guid usuarioId, int pagina, int tamano, CancellationToken cancelacion) =>
        PaginarAsync(contexto.Pedidos.AsNoTracking().Where(p => p.UsuarioId == usuarioId), pagina, tamano, cancelacion);

    public Task<(IReadOnlyList<Pedido> Pedidos, int Total)> ListarTodosAsync(IReadOnlyCollection<EstadoPedido>? estados, string? codigo, int pagina, int tamano, CancellationToken cancelacion)
    {
        // shortcut: sin índice por CreadoUtc para el listado general; añadirlo si los pedidos crecen.
        var todos = contexto.Pedidos.AsNoTracking();
        if (estados is not null) todos = todos.Where(p => estados.Contains(p.Estado));
        if (codigo is not null) todos = todos.Where(p => p.CodigoCreadora == codigo);
        return PaginarAsync(todos, pagina, tamano, cancelacion);
    }

    public async Task<IReadOnlyList<TotalPedidos>> TotalizarAsync(CancellationToken cancelacion) =>
        await contexto.Pedidos.GroupBy(p => new { p.CodigoCreadora, p.Estado })
            .Select(g => new TotalPedidos(g.Key.CodigoCreadora, g.Key.Estado, g.Count(), g.Sum(p => p.TotalMxn))).ToListAsync(cancelacion);

    private static async Task<(IReadOnlyList<Pedido> Pedidos, int Total)> PaginarAsync(IQueryable<Pedido> consulta, int pagina, int tamano, CancellationToken cancelacion)
    {
        var total = await consulta.CountAsync(cancelacion);
        var salto = (long)(pagina - 1) * tamano; // en long: una página enorme no debe desbordar a un salto negativo
        if (salto >= total) return ([], total);
        var lista = await consulta.OrderByDescending(p => p.CreadoUtc).ThenByDescending(p => p.Id)
            .Skip((int)salto).Take(tamano).Include(p => p.Lineas).ToListAsync(cancelacion);
        return (lista, total);
    }

    public Task<Pedido?> ObtenerPorIdAsync(Guid pedidoId, CancellationToken cancelacion) =>
        contexto.Pedidos.Include(p => p.Lineas).Include(p => p.Seguimientos).AsSplitQuery().FirstOrDefaultAsync(p => p.Id == pedidoId, cancelacion);

    public Task<Pedido?> ObtenerPorClaveAsync(Guid usuarioId, string clave, CancellationToken cancelacion) =>
        contexto.Pedidos.Include(p => p.Lineas).Include(p => p.Seguimientos).AsSplitQuery().FirstOrDefaultAsync(p => p.UsuarioId == usuarioId && p.ClaveIdempotencia == clave, cancelacion);

    public async Task<bool> CrearAsync(Pedido pedido, MensajeSalida mensaje, CancellationToken cancelacion)
    {
        contexto.Pedidos.Add(pedido);
        contexto.MensajesSalida.Add(mensaje);
        try
        {
            await contexto.SaveChangesAsync(cancelacion); // una sola transacción: pedido, líneas y mensaje o nada
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            contexto.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<bool> GuardarAsync(Pedido pedido, MensajeSalida? mensaje, CancellationToken cancelacion)
    {
        if (mensaje is not null) contexto.MensajesSalida.Add(mensaje);
        var cambiaEstado = contexto.Entry(pedido).Property(p => p.Estado).IsModified;
        try
        {
            await contexto.SaveChangesAsync(cancelacion);
            if (cambiaEstado) Avisar(pedido);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            contexto.ChangeTracker.Clear();
            return false;
        }
        // HU-32: dos eventos del mismo paquete a la vez; el que pierde se reintenta y ya lo ve registrado.
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 }
            && contexto.ChangeTracker.Entries<SeguimientoEnvio>().Any(x => x.State == EntityState.Added))
        {
            contexto.ChangeTracker.Clear();
            return false;
        }
    }

    /// <summary>El cambio ya está guardado: avisar (HU-35) nunca puede hacerlo fallar.</summary>
    private void Avisar(Pedido pedido)
    {
        try
        {
            avisos.Avisar(new AvisoPedido(pedido.UsuarioId, pedido.Id, pedido.Estado, pedido.ActualizadoUtc));
        }
        catch (Exception e)
        {
            registro.LogError(e, "Pedido {Pedido} en {Estado} sin aviso.", pedido.Id, pedido.Estado);
        }
    }
}
