using System.ComponentModel.DataAnnotations;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Dominio.Resenas;
using Mediator;

namespace BlackHellHeim.Aplicacion.Resenas;

// --- DTO (contrato 037) ---
/// <summary>Cuerpo del PUT. <c>Estrellas</c> admite nulo para responder 400 uniforme cuando falta; el contrato la declara obligatoria.</summary>
public sealed class ResenaSolicitud
{
    [Required]
    public int? Estrellas { get; init; }

    public string? Comentario { get; init; }

    public string? Alias { get; init; }
}

public sealed record ResenaDto(string Autora, int Estrellas, string? Comentario, DateTimeOffset CreadaUtc, DateTimeOffset ActualizadaUtc);

public sealed record MiResenaDto(int Estrellas, string? Comentario, string? Alias, bool Oculta, DateTimeOffset CreadaUtc, DateTimeOffset ActualizadaUtc);

public sealed record ConteoEstrellasDto(int Estrellas, int Total);

public sealed record ResumenResenasDto(double? Promedio, int Total, IReadOnlyList<ConteoEstrellasDto> Distribucion);

public sealed record PaginaResenasDto(ResumenResenasDto Resumen, IReadOnlyList<ResenaDto> Elementos, int Pagina, int Tamano, int Total);

public sealed record ResenaAdminDto(Guid Id, string DisenoSlug, string DisenoNombre, string Autora, int Estrellas, string? Comentario,
    bool Oculta, DateTimeOffset CreadaUtc, DateTimeOffset ActualizadaUtc);

public sealed record PaginaResenasAdminDto(IReadOnlyList<ResenaAdminDto> Elementos, int Pagina, int Tamano, int Total);

// --- Puerto ---
public interface IRepositorioResenas
{
    /// <summary>Id del diseño si está disponible como en el catálogo (publicado y con alguna variante activa); si no, null.</summary>
    Task<Guid?> BuscarDisenoDisponibleAsync(string slug, CancellationToken cancelacion);

    Task<bool> HaCompradoAsync(Guid usuarioId, Guid disenoId, CancellationToken cancelacion);

    /// <summary>Crea o reemplaza en una sola sentencia; la marca de oculta no cambia.</summary>
    Task GuardarAsync(Guid usuarioId, Guid disenoId, byte estrellas, string? comentario, string? alias, CancellationToken cancelacion);

    Task BorrarAsync(Guid usuarioId, string slug, CancellationToken cancelacion);

    Task<MiResenaDto?> ObtenerMiaAsync(Guid usuarioId, Guid disenoId, CancellationToken cancelacion);

    /// <summary>Solo visibles, de la más reciente a la más antigua, y cuántas hay por número de estrellas.</summary>
    Task<(IReadOnlyList<ResenaDto> Elementos, IReadOnlyDictionary<int, int> PorEstrellas)> ListarAsync(Guid disenoId, int salto, int tamano, CancellationToken cancelacion);

    Task<(IReadOnlyList<ResenaAdminDto> Elementos, int Total)> ListarAdminAsync(bool? oculta, int salto, int tamano, CancellationToken cancelacion);

    /// <summary>false si no existe una reseña vigente con ese id.</summary>
    Task<bool> CambiarOcultaAsync(Guid id, bool oculta, CancellationToken cancelacion);
}

// --- Casos de uso ---
public sealed record ListarResenasQuery(string Slug, int? Pagina, int? Tamano) : IQuery<ResultadoCasoDeUso<PaginaResenasDto>>;

public sealed record ObtenerMiResenaQuery(Guid UsuarioId, string Slug) : IQuery<ResultadoCasoDeUso<MiResenaDto>>;

public sealed record GuardarResenaComando(Guid UsuarioId, string Slug, ResenaSolicitud Datos) : ICommand<ResultadoCasoDeUso<bool>>;

public sealed record BorrarResenaComando(Guid UsuarioId, string Slug) : ICommand<ResultadoCasoDeUso<bool>>;

public sealed record ListarResenasAdminQuery(bool? Oculta, int? Pagina, int? Tamano) : IQuery<ResultadoCasoDeUso<PaginaResenasAdminDto>>;

public sealed record CambiarOcultaComando(Guid Id, bool Oculta) : ICommand<ResultadoCasoDeUso<bool>>;

internal static class Paginacion
{
    public const int PorOmision = 10;

    public static IReadOnlyList<ErrorCampo> Validar(int? pagina, int? tamano)
    {
        var e = new List<ErrorCampo>();
        if (pagina is < 1) e.Add(new ErrorCampo("pagina", "La página debe ser 1 o mayor."));
        if (tamano is < 1 or > 50) e.Add(new ErrorCampo("tamano", "El tamaño debe estar entre 1 y 50."));
        return e;
    }

    public static (int Pagina, int Tamano, int Salto) Calcular(int? pagina, int? tamano)
    {
        var (p, t) = (pagina ?? 1, tamano ?? PorOmision);
        return (p, t, (int)Math.Min((long)(p - 1) * t, int.MaxValue));
    }
}

public sealed class ValidadorListarResenas : IValidadorSolicitud<ListarResenasQuery>
{
    public IReadOnlyList<ErrorCampo> Validar(ListarResenasQuery q) => Paginacion.Validar(q.Pagina, q.Tamano);
}

public sealed class ValidadorListarResenasAdmin : IValidadorSolicitud<ListarResenasAdminQuery>
{
    public IReadOnlyList<ErrorCampo> Validar(ListarResenasAdminQuery q) => Paginacion.Validar(q.Pagina, q.Tamano);
}

public sealed class ValidadorGuardarResena : IValidadorSolicitud<GuardarResenaComando>
{
    public IReadOnlyList<ErrorCampo> Validar(GuardarResenaComando c)
    {
        var e = new List<ErrorCampo>();
        if (c.Datos.Estrellas is null or < Resena.MinEstrellas or > Resena.MaxEstrellas)
            e.Add(new ErrorCampo("estrellas", "Las estrellas deben ser un entero de 1 a 5."));
        if (Resena.Recortar(c.Datos.Comentario)?.Length > Resena.MaxComentario)
            e.Add(new ErrorCampo("comentario", $"El comentario admite como máximo {Resena.MaxComentario} caracteres."));
        var alias = Resena.Recortar(c.Datos.Alias);
        if (alias?.Length > Resena.MaxAlias || alias?.Contains('@') == true)
            e.Add(new ErrorCampo("alias", $"El alias admite como máximo {Resena.MaxAlias} caracteres y no puede contener «@»."));
        return e;
    }
}

internal static class ErroresResena
{
    public static ResultadoCasoDeUso<T> SinPlayera<T>(IContextoEjecucion contexto) =>
        ResultadoCasoDeUso<T>.Fallo(ErrorUniforme.NoEncontrado("No existe una playera con ese slug.", contexto.IdCorrelacion));
}

public sealed class ManejadorListarResenas(IRepositorioResenas repo, IContextoEjecucion contexto)
    : IQueryHandler<ListarResenasQuery, ResultadoCasoDeUso<PaginaResenasDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PaginaResenasDto>> Handle(ListarResenasQuery q, CancellationToken cancelacion)
    {
        if (await repo.BuscarDisenoDisponibleAsync(q.Slug.Trim().ToLowerInvariant(), cancelacion) is not { } diseno)
            return ErroresResena.SinPlayera<PaginaResenasDto>(contexto);
        var (pagina, tamano, salto) = Paginacion.Calcular(q.Pagina, q.Tamano);
        var (elementos, porEstrellas) = await repo.ListarAsync(diseno, salto, tamano, cancelacion);
        var distribucion = Enumerable.Range(Resena.MinEstrellas, Resena.MaxEstrellas)
            .Select(n => new ConteoEstrellasDto(n, porEstrellas.GetValueOrDefault(n))).ToList();
        var total = distribucion.Sum(d => d.Total);
        double? promedio = total == 0 ? null : Math.Round((double)distribucion.Sum(d => d.Estrellas * d.Total) / total, 2, MidpointRounding.AwayFromZero);
        return ResultadoCasoDeUso<PaginaResenasDto>.Exito(
            new PaginaResenasDto(new ResumenResenasDto(promedio, total, distribucion), elementos, pagina, tamano, total));
    }
}

public sealed class ManejadorObtenerMiResena(IRepositorioResenas repo, IContextoEjecucion contexto)
    : IQueryHandler<ObtenerMiResenaQuery, ResultadoCasoDeUso<MiResenaDto>>
{
    public async ValueTask<ResultadoCasoDeUso<MiResenaDto>> Handle(ObtenerMiResenaQuery q, CancellationToken cancelacion)
    {
        if (await repo.BuscarDisenoDisponibleAsync(q.Slug.Trim().ToLowerInvariant(), cancelacion) is not { } diseno)
            return ErroresResena.SinPlayera<MiResenaDto>(contexto);
        return await repo.ObtenerMiaAsync(q.UsuarioId, diseno, cancelacion) is { } mia
            ? ResultadoCasoDeUso<MiResenaDto>.Exito(mia)
            : ResultadoCasoDeUso<MiResenaDto>.Fallo(ErrorUniforme.NoEncontrado("No has reseñado esta playera.", contexto.IdCorrelacion));
    }
}

public sealed class ManejadorGuardarResena(IRepositorioResenas repo, IContextoEjecucion contexto)
    : ICommandHandler<GuardarResenaComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(GuardarResenaComando c, CancellationToken cancelacion)
    {
        if (await repo.BuscarDisenoDisponibleAsync(c.Slug.Trim().ToLowerInvariant(), cancelacion) is not { } diseno)
            return ErroresResena.SinPlayera<bool>(contexto);
        if (!await repo.HaCompradoAsync(c.UsuarioId, diseno, cancelacion))
            return ResultadoCasoDeUso<bool>.Fallo(ErrorUniforme.CompraRequerida(contexto.IdCorrelacion));
        await repo.GuardarAsync(c.UsuarioId, diseno, (byte)c.Datos.Estrellas!.Value,
            Resena.Recortar(c.Datos.Comentario), Resena.Recortar(c.Datos.Alias), cancelacion);
        return ResultadoCasoDeUso<bool>.Exito(true);
    }
}

public sealed class ManejadorBorrarResena(IRepositorioResenas repo) : ICommandHandler<BorrarResenaComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(BorrarResenaComando c, CancellationToken cancelacion)
    {
        await repo.BorrarAsync(c.UsuarioId, c.Slug.Trim().ToLowerInvariant(), cancelacion);
        return ResultadoCasoDeUso<bool>.Exito(true);
    }
}

public sealed class ManejadorListarResenasAdmin(IRepositorioResenas repo)
    : IQueryHandler<ListarResenasAdminQuery, ResultadoCasoDeUso<PaginaResenasAdminDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PaginaResenasAdminDto>> Handle(ListarResenasAdminQuery q, CancellationToken cancelacion)
    {
        var (pagina, tamano, salto) = Paginacion.Calcular(q.Pagina, q.Tamano);
        var (elementos, total) = await repo.ListarAdminAsync(q.Oculta, salto, tamano, cancelacion);
        return ResultadoCasoDeUso<PaginaResenasAdminDto>.Exito(new PaginaResenasAdminDto(elementos, pagina, tamano, total));
    }
}

public sealed class ManejadorCambiarOculta(IRepositorioResenas repo, IContextoEjecucion contexto)
    : ICommandHandler<CambiarOcultaComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(CambiarOcultaComando c, CancellationToken cancelacion) =>
        await repo.CambiarOcultaAsync(c.Id, c.Oculta, cancelacion)
            ? ResultadoCasoDeUso<bool>.Exito(true)
            : ResultadoCasoDeUso<bool>.Fallo(ErrorUniforme.NoEncontrado("No existe esa reseña.", contexto.IdCorrelacion));
}
