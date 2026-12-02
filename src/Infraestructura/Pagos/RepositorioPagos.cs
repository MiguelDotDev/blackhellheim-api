using BlackHellHeim.Aplicacion.Pagos;
using BlackHellHeim.Dominio.Pagos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BlackHellHeim.Infraestructura.Pagos;

public sealed class RepositorioPagos(ContextoBlackHellHeim contexto) : IRepositorioPagos
{
    public async Task<IReadOnlyList<IntentoPago>> ListarAsync(Guid pedidoId, CancellationToken cancelacion) =>
        await contexto.IntentosPago.Where(i => i.PedidoId == pedidoId).ToListAsync(cancelacion);

    public Task<IntentoPago?> ObtenerPorSesionAsync(string sesionId, CancellationToken cancelacion) =>
        contexto.IntentosPago.FirstOrDefaultAsync(i => i.SesionStripeId == sesionId, cancelacion);

    public Task<bool> GuardarInicioAsync(Pedido pedido, IntentoPago nuevo, CancellationToken cancelacion)
    {
        contexto.IntentosPago.Add(nuevo); // el pedido y los intentos anteriores ya están en el contexto: un solo SaveChanges
        return IntentarGuardarAsync(cancelacion);
    }

    public Task<bool> GuardarAsync(IntentoPago intento, CancellationToken cancelacion) => IntentarGuardarAsync(cancelacion);

    private async Task<bool> IntentarGuardarAsync(CancellationToken cancelacion)
    {
        try
        {
            await contexto.SaveChangesAsync(cancelacion);
            return true;
        }
        // Perdió la carrera: pedido o intento cambiado, intento vigente repetido o víctima de interbloqueo.
        catch (Exception e) when (e is DbUpdateConcurrencyException || e.GetBaseException() is SqlException { Number: 2601 or 2627 or 1205 })
        {
            contexto.ChangeTracker.Clear();
            return false;
        }
    }
}
