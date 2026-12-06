using BlackHellHeim.Aplicacion.Resenas;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Resenas;
using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BlackHellHeim.Infraestructura.Resenas;

public sealed class RepositorioResenas(ContextoBlackHellHeim contexto, TimeProvider reloj) : IRepositorioResenas
{
    private IQueryable<Resena> Vigentes() => contexto.Resenas.AsNoTracking().Where(r => r.EliminadaUtc == null);

    public Task<Guid?> BuscarDisenoDisponibleAsync(string slug, CancellationToken cancelacion) =>
        contexto.Disenos.AsNoTracking().Where(d => d.Slug == slug && d.Estado == EstadoDiseno.Publicado && d.Variantes.Any(v => v.Activa))
            .Select(d => (Guid?)d.Id).FirstOrDefaultAsync(cancelacion);

    public Task<bool> HaCompradoAsync(Guid usuarioId, Guid disenoId, CancellationToken cancelacion) =>
        contexto.Pedidos.AnyAsync(p => p.UsuarioId == usuarioId && Resena.EstadosDeCompra.Contains(p.Estado)
            && p.Lineas.Any(l => l.DisenoId == disenoId), cancelacion);

    public async Task GuardarAsync(Guid usuarioId, Guid disenoId, byte estrellas, string? comentario, string? alias, CancellationToken cancelacion)
    {
        var ahora = reloj.GetUtcNow();
        // Sin bloqueos de rango (un MERGE con HOLDLOCK se interbloqueaba): el índice único arbitra y quien pierde el alta reemplaza.
        var intento = 1;
        while (true)
        {
            // Una lápida revive como reseña nueva; la marca de oculta no se toca.
            var cambiadas = await contexto.Database.ExecuteSqlAsync($"""
                UPDATE dbo.Resenas SET Estrellas = {estrellas}, Comentario = {comentario}, Alias = {alias}, ActualizadaUtc = {ahora},
                    CreadaUtc = CASE WHEN EliminadaUtc IS NULL THEN CreadaUtc ELSE {ahora} END, EliminadaUtc = NULL
                WHERE UsuarioId = {usuarioId} AND DisenoId = {disenoId}
                """, cancelacion);
            if (cambiadas > 0) return;
            try
            {
                await contexto.Database.ExecuteSqlAsync($"""
                    INSERT dbo.Resenas (Id, UsuarioId, DisenoId, Estrellas, Comentario, Alias, Oculta, CreadaUtc, ActualizadaUtc)
                    VALUES ({Guid.NewGuid()}, {usuarioId}, {disenoId}, {estrellas}, {comentario}, {alias}, 0, {ahora}, {ahora})
                    """, cancelacion);
                return;
            }
            catch (SqlException e) when (e.Number is 2601 or 2627 && intento < 3)
            {
                intento++; // Otra petición de la misma usuaria insertó primero: se vuelve a intentar el reemplazo.
            }
        }
    }

    public Task BorrarAsync(Guid usuarioId, string slug, CancellationToken cancelacion)
    {
        var ahora = reloj.GetUtcNow();
        // Una oculta no se borra: pierde su texto y conserva la marca, para que borrar y volver a escribir no evada a la administradora.
        return contexto.Database.ExecuteSqlAsync($"""
            UPDATE r SET Comentario = NULL, Alias = NULL, EliminadaUtc = {ahora}
            FROM dbo.Resenas r JOIN dbo.Disenos d ON d.Id = r.DisenoId
            WHERE r.UsuarioId = {usuarioId} AND d.Slug = {slug} AND r.Oculta = 1 AND r.EliminadaUtc IS NULL;
            DELETE r FROM dbo.Resenas r JOIN dbo.Disenos d ON d.Id = r.DisenoId
            WHERE r.UsuarioId = {usuarioId} AND d.Slug = {slug} AND r.Oculta = 0;
            """, cancelacion);
    }

    public Task<MiResenaDto?> ObtenerMiaAsync(Guid usuarioId, Guid disenoId, CancellationToken cancelacion) =>
        Vigentes().Where(r => r.UsuarioId == usuarioId && r.DisenoId == disenoId)
            .Select(r => new MiResenaDto(r.Estrellas, r.Comentario, r.Alias, r.Oculta, r.CreadaUtc, r.ActualizadaUtc))
            .FirstOrDefaultAsync(cancelacion);

    public async Task<(IReadOnlyList<ResenaDto> Elementos, IReadOnlyDictionary<int, int> PorEstrellas)> ListarAsync(
        Guid disenoId, int salto, int tamano, CancellationToken cancelacion)
    {
        var visibles = Vigentes().Where(r => r.DisenoId == disenoId && !r.Oculta);
        var porEstrellas = await visibles.GroupBy(r => r.Estrellas).Select(g => new { g.Key, Total = g.Count() })
            .ToDictionaryAsync(x => (int)x.Key, x => x.Total, cancelacion);
        var elementos = await visibles.OrderByDescending(r => r.CreadaUtc).ThenBy(r => r.Id).Skip(salto).Take(tamano)
            .Select(r => new ResenaDto(r.Alias ?? Resena.AutoraSinAlias, r.Estrellas, r.Comentario, r.CreadaUtc, r.ActualizadaUtc))
            .ToListAsync(cancelacion);
        return (elementos, porEstrellas);
    }

    public async Task<(IReadOnlyList<ResenaAdminDto> Elementos, int Total)> ListarAdminAsync(bool? oculta, int salto, int tamano, CancellationToken cancelacion)
    {
        var consulta = Vigentes().Where(r => oculta == null || r.Oculta == oculta);
        var total = await consulta.CountAsync(cancelacion);
        var elementos = await consulta.OrderByDescending(r => r.CreadaUtc).ThenBy(r => r.Id).Skip(salto).Take(tamano)
            .Join(contexto.Disenos, r => r.DisenoId, d => d.Id, (r, d) => new { r, d.Slug, d.Nombre })
            .OrderByDescending(x => x.r.CreadaUtc).ThenBy(x => x.r.Id)
            .Select(x => new ResenaAdminDto(x.r.Id, x.Slug, x.Nombre, x.r.Alias ?? Resena.AutoraSinAlias, x.r.Estrellas, x.r.Comentario,
                x.r.Oculta, x.r.CreadaUtc, x.r.ActualizadaUtc))
            .ToListAsync(cancelacion);
        return (elementos, total);
    }

    public async Task<bool> CambiarOcultaAsync(Guid id, bool oculta, CancellationToken cancelacion) =>
        await contexto.Resenas.Where(r => r.Id == id && r.EliminadaUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Oculta, oculta), cancelacion) > 0;
}
