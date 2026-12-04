using BlackHellHeim.Aplicacion.Creadoras;
using BlackHellHeim.Dominio.Creadoras;
using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BlackHellHeim.Infraestructura.Creadoras;

public sealed class RepositorioCodigosCreadora(ContextoBlackHellHeim contexto) : IRepositorioCodigosCreadora
{
    public Task<bool> EstaDisponibleAsync(string codigo, CancellationToken cancelacion) =>
        contexto.CodigosCreadora.AnyAsync(c => c.Codigo == codigo && c.Activo, cancelacion);

    public async Task<bool> CrearAsync(CodigoCreadora codigo, CancellationToken cancelacion)
    {
        contexto.CodigosCreadora.Add(codigo);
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

    public async Task<IReadOnlyList<CodigoCreadora>> ListarTodosAsync(CancellationToken cancelacion) =>
        await contexto.CodigosCreadora.AsNoTracking().OrderBy(c => c.Codigo).ToListAsync(cancelacion);

    public async Task<(IReadOnlyList<CodigoCreadora> Codigos, int Total)> ListarAsync(int pagina, int tamano, CancellationToken cancelacion)
    {
        var todos = contexto.CodigosCreadora.AsNoTracking();
        var total = await todos.CountAsync(cancelacion);
        var salto = (long)(pagina - 1) * tamano;
        if (salto >= total) return ([], total);
        return (await todos.OrderByDescending(c => c.CreadoUtc).ThenBy(c => c.Codigo).Skip((int)salto).Take(tamano).ToListAsync(cancelacion), total);
    }
}
