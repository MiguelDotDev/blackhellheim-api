using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BlackHellHeim.Infraestructura.Pedidos;

public sealed class RepositorioBorradores(ContextoBlackHellHeim contexto) : IRepositorioBorradores
{
    public Task<BorradorPedido?> ObtenerAsync(Guid pedidoId, CancellationToken cancelacion) =>
        contexto.BorradoresPedido.FirstOrDefaultAsync(b => b.PedidoId == pedidoId, cancelacion);

    public async Task<bool> GuardarAsync(BorradorPedido borrador, CancellationToken cancelacion)
    {
        if (contexto.Entry(borrador).State == EntityState.Detached) contexto.BorradoresPedido.Add(borrador);
        try
        {
            await contexto.SaveChangesAsync(cancelacion);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            contexto.ChangeTracker.Clear();
            return false;
        }
    }
}

public sealed class RepositorioSalida(ContextoBlackHellHeim contexto) : IRepositorioSalida
{
    private const int MaxError = 500;

    public async Task<IReadOnlyList<MensajePendiente>> ListarVencidosAsync(string tipo, DateTimeOffset ahora, int maximo, CancellationToken cancelacion) =>
        await contexto.MensajesSalida.AsNoTracking()
            .Where(m => m.Tipo == tipo && m.ProcesadoUtc == null && (m.ProximoIntentoUtc == null || m.ProximoIntentoUtc <= ahora))
            .OrderBy(m => m.CreadoUtc).Take(maximo)
            .Select(m => new MensajePendiente(m.Id, m.Carga, m.Intentos)).ToListAsync(cancelacion);

    public async Task<bool> ReclamarAsync(Guid id, int intentosLeidos, DateTimeOffset ahora, DateTimeOffset apartadoHasta, CancellationToken cancelacion) =>
        await contexto.MensajesSalida
            .Where(m => m.Id == id && m.Intentos == intentosLeidos && m.ProcesadoUtc == null && (m.ProximoIntentoUtc == null || m.ProximoIntentoUtc <= ahora))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Intentos, intentosLeidos + 1).SetProperty(m => m.ProximoIntentoUtc, apartadoHasta), cancelacion) == 1;

    public Task AnotarAsync(Guid id, int intentos, DateTimeOffset? procesado, DateTimeOffset? proximo, string? error, CancellationToken cancelacion)
    {
        if (error?.Length > MaxError) error = error[..MaxError];
        return contexto.MensajesSalida.Where(m => m.Id == id && m.Intentos == intentos && m.ProcesadoUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ProcesadoUtc, procesado).SetProperty(m => m.ProximoIntentoUtc, proximo)
                .SetProperty(m => m.Error, error), cancelacion);
    }
}
