using BlackHellHeim.Aplicacion.Catalogo;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Dominio.Deseos;
using Mediator;

namespace BlackHellHeim.Aplicacion.Deseos;

// --- DTO (contrato 036) ---
public sealed record DeseoDto(string Slug, string Nombre, string? ImagenUrl, decimal? PrecioDesdeMxn);

public sealed record PaginaDeseosDto(IReadOnlyList<DeseoDto> Elementos, int Pagina, int Tamano, int Total);

// --- Puerto ---
public enum ResultadoAgregar { EnLista, NoDisponible, ListaLlena }

public interface IRepositorioDeseos
{
    /// <summary>Idempotente. «Disponible» significa lo mismo que en el catálogo: publicado y con alguna variante activa.</summary>
    Task<ResultadoAgregar> AgregarAsync(Guid usuarioId, string slug, CancellationToken cancelacion);

    Task QuitarAsync(Guid usuarioId, string slug, CancellationToken cancelacion);

    /// <summary>Solo diseños disponibles, del más reciente al más antiguo, y su total.</summary>
    Task<(IReadOnlyList<FilaDiseno> Filas, int Total)> ListarAsync(Guid usuarioId, int salto, int tamano, CancellationToken cancelacion);
}

// --- Casos de uso ---
public sealed record ListarDeseosQuery(Guid UsuarioId, int? Pagina, int? Tamano) : IQuery<ResultadoCasoDeUso<PaginaDeseosDto>>;

public sealed record AgregarDeseoComando(Guid UsuarioId, string DisenoSlug) : ICommand<ResultadoCasoDeUso<bool>>;

public sealed record QuitarDeseoComando(Guid UsuarioId, string DisenoSlug) : ICommand<ResultadoCasoDeUso<bool>>;

public sealed class ValidadorListarDeseos : IValidadorSolicitud<ListarDeseosQuery>
{
    public IReadOnlyList<ErrorCampo> Validar(ListarDeseosQuery q)
    {
        var e = new List<ErrorCampo>();
        if (q.Pagina is < 1) e.Add(new ErrorCampo("pagina", "La página debe ser 1 o mayor."));
        if (q.Tamano is < 1 or > 50) e.Add(new ErrorCampo("tamano", "El tamaño debe estar entre 1 y 50."));
        return e;
    }
}

public sealed class ManejadorListarDeseos(IRepositorioDeseos repo, ICalculadoraPrecios precios)
    : IQueryHandler<ListarDeseosQuery, ResultadoCasoDeUso<PaginaDeseosDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PaginaDeseosDto>> Handle(ListarDeseosQuery q, CancellationToken cancelacion)
    {
        var pagina = q.Pagina ?? 1;
        var tamano = q.Tamano ?? 12;
        var salto = (int)Math.Min((long)(pagina - 1) * tamano, int.MaxValue);
        var (filas, total) = await repo.ListarAsync(q.UsuarioId, salto, tamano, cancelacion);
        var calculo = filas.Count == 0 ? null : await precios.PrepararAsync(cancelacion);
        // Igual que el catálogo: sin precio calculable en alguna variante, el «desde» es null.
        var elementos = filas.Select(f =>
        {
            var calculados = f.Variantes.Select(v => calculo?.Calcular(v.CostoBaseUsd).PrecioFinalMxn).ToList();
            return new DeseoDto(f.Slug, f.Nombre, f.ImagenUrl, calculados.Any(p => p is null) ? null : calculados.Min());
        }).ToList();
        return ResultadoCasoDeUso<PaginaDeseosDto>.Exito(new PaginaDeseosDto(elementos, pagina, tamano, total));
    }
}

public sealed class ManejadorAgregarDeseo(IRepositorioDeseos repo, IContextoEjecucion contexto)
    : ICommandHandler<AgregarDeseoComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(AgregarDeseoComando c, CancellationToken cancelacion) =>
        await repo.AgregarAsync(c.UsuarioId, c.DisenoSlug.Trim().ToLowerInvariant(), cancelacion) switch
        {
            ResultadoAgregar.NoDisponible => ResultadoCasoDeUso<bool>.Fallo(
                ErrorUniforme.NoEncontrado("No existe una playera con ese slug.", contexto.IdCorrelacion)),
            ResultadoAgregar.ListaLlena => ResultadoCasoDeUso<bool>.Fallo(
                ErrorUniforme.Conflicto($"Tu lista de deseos admite como máximo {Deseo.Maximo} playeras. Quita alguna para agregar otra.", contexto.IdCorrelacion)),
            _ => ResultadoCasoDeUso<bool>.Exito(true)
        };
}

public sealed class ManejadorQuitarDeseo(IRepositorioDeseos repo) : ICommandHandler<QuitarDeseoComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(QuitarDeseoComando c, CancellationToken cancelacion)
    {
        await repo.QuitarAsync(c.UsuarioId, c.DisenoSlug.Trim().ToLowerInvariant(), cancelacion);
        return ResultadoCasoDeUso<bool>.Exito(true);
    }
}
