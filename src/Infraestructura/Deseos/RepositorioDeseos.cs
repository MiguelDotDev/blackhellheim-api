using BlackHellHeim.Aplicacion.Catalogo;
using BlackHellHeim.Aplicacion.Deseos;
using BlackHellHeim.Dominio.Deseos;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BlackHellHeim.Infraestructura.Deseos;

public sealed class RepositorioDeseos(ContextoBlackHellHeim contexto, TimeProvider reloj) : IRepositorioDeseos
{
    private IQueryable<Diseno> Disponibles() =>
        contexto.Disenos.AsNoTracking().Where(d => d.Estado == EstadoDiseno.Publicado && d.Variantes.Any(v => v.Activa));

    public async Task<ResultadoAgregar> AgregarAsync(Guid usuarioId, string slug, CancellationToken cancelacion)
    {
        var disenoId = await Disponibles().Where(d => d.Slug == slug).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(cancelacion);
        if (disenoId is null) return ResultadoAgregar.NoDisponible;

        var ahora = reloj.GetUtcNow();
        try
        {
            // Una sola sentencia: UPDLOCK + HOLDLOCK sobre las filas de la usuaria serializa sus altas y el máximo no se rebasa en paralelo.
            await contexto.Database.ExecuteSqlAsync($"""
                INSERT dbo.ListaDeseos (UsuarioId, DisenoId, CreadoUtc)
                SELECT {usuarioId}, {disenoId}, {ahora}
                WHERE NOT EXISTS (SELECT 1 FROM dbo.ListaDeseos WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = {usuarioId} AND DisenoId = {disenoId})
                  AND (SELECT COUNT(*) FROM dbo.ListaDeseos l WITH (UPDLOCK, HOLDLOCK)
                       JOIN dbo.Disenos d ON d.Id = l.DisenoId
                       WHERE l.UsuarioId = {usuarioId} AND d.Estado = 'Publicado'
                         AND EXISTS (SELECT 1 FROM dbo.DisenosVariantes dv JOIN dbo.Variantes v ON v.Id = dv.VarianteId
                                     WHERE dv.DisenoId = d.Id AND v.Activa = 1)) < {Deseo.Maximo}
                """, cancelacion);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { return ResultadoAgregar.EnLista; }

        // Cero filas puede ser «ya estaba» o «lista llena»: se distingue mirando si quedó guardado.
        return await contexto.Deseos.AnyAsync(x => x.UsuarioId == usuarioId && x.DisenoId == disenoId, cancelacion)
            ? ResultadoAgregar.EnLista
            : ResultadoAgregar.ListaLlena;
    }

    public Task QuitarAsync(Guid usuarioId, string slug, CancellationToken cancelacion) =>
        contexto.Deseos.Where(x => x.UsuarioId == usuarioId && contexto.Disenos.Any(d => d.Id == x.DisenoId && d.Slug == slug))
            .ExecuteDeleteAsync(cancelacion);

    public async Task<(IReadOnlyList<FilaDiseno> Filas, int Total)> ListarAsync(Guid usuarioId, int salto, int tamano, CancellationToken cancelacion)
    {
        var consulta = contexto.Deseos.Where(x => x.UsuarioId == usuarioId)
            .Join(Disponibles(), x => x.DisenoId, d => d.Id, (x, d) => new { x.CreadoUtc, Diseno = d });
        var total = await consulta.CountAsync(cancelacion);
        var filas = await consulta.OrderByDescending(x => x.CreadoUtc).ThenBy(x => x.Diseno.Id).Skip(salto).Take(tamano)
            .Select(x => new FilaDiseno(x.Diseno.Id, x.Diseno.Slug, x.Diseno.Nombre, x.Diseno.Descripcion,
                x.Diseno.ArchivoArte != null ? x.Diseno.ArchivoArte.Url : null, x.Diseno.CreadoUtc,
                x.Diseno.Variantes.Where(v => v.Activa).Select(v => new FilaVariante(v.Id, v.Color, v.CodigoColor, v.Talla, v.CostoBaseUsd)).ToList()))
            .ToListAsync(cancelacion);
        return (filas, total);
    }
}
