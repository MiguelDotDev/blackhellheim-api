using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BlackHellHeim.Infraestructura.Pedidos;

public sealed class RepositorioPedidos(ContextoBlackHellHeim contexto) : IRepositorioPedidos
{
    public Task<Pedido?> ObtenerAsync(Guid usuarioId, Guid pedidoId, CancellationToken cancelacion) =>
        contexto.Pedidos.Include(p => p.Lineas).FirstOrDefaultAsync(p => p.Id == pedidoId && p.UsuarioId == usuarioId, cancelacion);

    public Task<Pedido?> ObtenerPorIdAsync(Guid pedidoId, CancellationToken cancelacion) =>
        contexto.Pedidos.Include(p => p.Lineas).FirstOrDefaultAsync(p => p.Id == pedidoId, cancelacion);

    public Task<Pedido?> ObtenerPorClaveAsync(Guid usuarioId, string clave, CancellationToken cancelacion) =>
        contexto.Pedidos.Include(p => p.Lineas).FirstOrDefaultAsync(p => p.UsuarioId == usuarioId && p.ClaveIdempotencia == clave, cancelacion);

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
        try
        {
            await contexto.SaveChangesAsync(cancelacion);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            contexto.ChangeTracker.Clear();
            return false;
        }
    }
}
