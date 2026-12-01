using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Dominio.Carritos;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BlackHellHeim.Infraestructura.Carritos;

public sealed class RepositorioCarritos(ContextoBlackHellHeim contexto, TimeProvider reloj) : IRepositorioCarritos
{
    public Task<Carrito?> ObtenerAsync(Guid usuarioId, CancellationToken cancelacion) =>
        contexto.Carritos.Include(c => c.Lineas).FirstOrDefaultAsync(c => c.UsuarioId == usuarioId, cancelacion);

    public async Task<Carrito> ObtenerOCrearAsync(Guid usuarioId, CancellationToken cancelacion) =>
        await ObtenerAsync(usuarioId, cancelacion) ?? Carrito.Crear(usuarioId, reloj.GetUtcNow());

    public async Task<bool> GuardarAsync(Carrito carrito, CancellationToken cancelacion)
    {
        if (contexto.Entry(carrito).State == EntityState.Detached) contexto.Carritos.Add(carrito);
        try
        {
            await contexto.SaveChangesAsync(cancelacion);
            return true;
        }
        // Otra petición creó el carrito o la misma línea (índices únicos) o borró la fila que íbamos a cambiar: se descarta y se reintenta.
        catch (Exception e) when (e is DbUpdateConcurrencyException || e is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } })
        {
            contexto.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<ResolucionLinea> ResolverAsync(string disenoSlug, Guid varianteId, CancellationToken cancelacion)
    {
        var diseno = await contexto.Disenos.AsNoTracking().Where(d => d.Slug == disenoSlug).Select(d => new
        {
            d.Id,
            Publicado = d.Estado == EstadoDiseno.Publicado,
            Par = d.Variantes.Any(v => v.Id == varianteId)
        }).FirstOrDefaultAsync(cancelacion);
        var variante = await contexto.Variantes.AsNoTracking().Where(v => v.Id == varianteId).Select(v => new { v.Activa }).FirstOrDefaultAsync(cancelacion);
        return new ResolucionLinea(diseno?.Id, diseno?.Publicado ?? false, variante is not null, variante?.Activa ?? false, diseno?.Par ?? false);
    }

    public async Task<IReadOnlyList<DetalleLinea>> DetallarAsync(IReadOnlyCollection<(Guid DisenoId, Guid VarianteId)> pares, CancellationToken cancelacion)
    {
        var disenoIds = pares.Select(p => p.DisenoId).Distinct().ToList();
        var varianteIds = pares.Select(p => p.VarianteId).Distinct().ToList();
        // Una sola consulta: cada diseño con sus variantes (de la tabla de unión) que están en el carrito.
        var disenos = await contexto.Disenos.AsNoTracking().Where(d => disenoIds.Contains(d.Id)).Select(d => new
        {
            d.Id,
            d.Slug,
            d.Nombre,
            Publicado = d.Estado == EstadoDiseno.Publicado,
            Variantes = d.Variantes.Where(v => varianteIds.Contains(v.Id))
                .Select(v => new { v.Id, v.Color, v.Talla, v.CostoBaseUsd, v.Activa }).ToList()
        }).ToListAsync(cancelacion);

        var detalles = new List<DetalleLinea>();
        foreach (var (disenoId, varianteId) in pares)
        {
            var d = disenos.FirstOrDefault(x => x.Id == disenoId);
            var v = d?.Variantes.FirstOrDefault(x => x.Id == varianteId);
            if (d is null || v is null) continue; // la FK compuesta impide que la pareja desaparezca de la base
            detalles.Add(new DetalleLinea(d.Id, v.Id, d.Slug, d.Nombre, v.Color, v.Talla, v.CostoBaseUsd, d.Publicado && v.Activa));
        }

        return detalles;
    }

    public Task VaciarAsync(Guid usuarioId, CancellationToken cancelacion) =>
        contexto.LineasCarrito.Where(l => contexto.Carritos.Any(c => c.Id == l.CarritoId && c.UsuarioId == usuarioId)).ExecuteDeleteAsync(cancelacion);

    public async Task<IReadOnlyDictionary<Guid, int>> IdsProveedorAsync(IReadOnlyCollection<Guid> varianteIds, CancellationToken cancelacion) =>
        await contexto.Variantes.AsNoTracking().Where(v => varianteIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.PrintfulVarianteId, cancelacion);
}
