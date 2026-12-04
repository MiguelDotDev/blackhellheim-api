using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Dominio.Creadoras;
using Mediator;

namespace BlackHellHeim.Aplicacion.Creadoras;

public sealed record ValidarCodigoSolicitud(string? Codigo);

public sealed record CodigoValidoDto(string Codigo);

public sealed record CrearCodigoCreadoraSolicitud(string? Codigo, string? NombreCreadora);

public sealed record CodigoCreadoraDto(string Codigo, string NombreCreadora, bool Activo, DateTimeOffset CreadoUtc);

public sealed record PaginaCodigosCreadoraDto(IReadOnlyList<CodigoCreadoraDto> Elementos, int Pagina, int Tamano, int Total);

public interface IRepositorioCodigosCreadora
{
    /// <summary>true solo si el código (ya normalizado) existe y está activo.</summary>
    Task<bool> EstaDisponibleAsync(string codigo, CancellationToken cancelacion);

    /// <summary>false si el código ya existe.</summary>
    Task<bool> CrearAsync(CodigoCreadora codigo, CancellationToken cancelacion);

    Task<(IReadOnlyList<CodigoCreadora> Codigos, int Total)> ListarAsync(int pagina, int tamano, CancellationToken cancelacion);

    /// <summary>Todos, activos o no, por código ascendente (resumen de ventas, HU-38).</summary>
    // shortcut: sin paginar porque los códigos se crean a mano; paginar si llegan a cientos.
    Task<IReadOnlyList<CodigoCreadora>> ListarTodosAsync(CancellationToken cancelacion);
}

public static class MensajesCodigoCreadora
{
    public const string Formato = "El código tiene de 4 a 20 letras o números.";

    /// <summary>Un solo texto para inexistente e inactivo: no permite distinguirlos.</summary>
    public const string NoDisponible = "Ese código no está disponible.";
}

public sealed record ValidarCodigoCreadoraQuery(string? Codigo) : IQuery<ResultadoCasoDeUso<CodigoValidoDto>>;

public sealed record CrearCodigoCreadoraComando(CrearCodigoCreadoraSolicitud Solicitud) : ICommand<ResultadoCasoDeUso<CodigoCreadoraDto>>;

public sealed record ListarCodigosCreadoraQuery(int? Pagina, int? Tamano) : IQuery<ResultadoCasoDeUso<PaginaCodigosCreadoraDto>>;

public sealed class ValidadorValidarCodigoCreadora : IValidadorSolicitud<ValidarCodigoCreadoraQuery>
{
    public IReadOnlyList<ErrorCampo> Validar(ValidarCodigoCreadoraQuery q) =>
        CodigoCreadora.Normalizar(q.Codigo) is null ? [new ErrorCampo("codigo", MensajesCodigoCreadora.Formato)] : [];
}

public sealed class ValidadorCrearCodigoCreadora : IValidadorSolicitud<CrearCodigoCreadoraComando>
{
    public IReadOnlyList<ErrorCampo> Validar(CrearCodigoCreadoraComando c)
    {
        var e = new List<ErrorCampo>();
        if (CodigoCreadora.Normalizar(c.Solicitud.Codigo) is null) e.Add(new ErrorCampo("codigo", MensajesCodigoCreadora.Formato));
        var nombre = c.Solicitud.NombreCreadora?.Trim();
        if (string.IsNullOrEmpty(nombre)) e.Add(new ErrorCampo("nombreCreadora", "El nombre de la creadora es obligatorio."));
        else if (nombre.Length > CodigoCreadora.MaxNombre) e.Add(new ErrorCampo("nombreCreadora", $"Admite como máximo {CodigoCreadora.MaxNombre} caracteres."));
        return e;
    }
}

public sealed class ValidadorListarCodigosCreadora : IValidadorSolicitud<ListarCodigosCreadoraQuery>
{
    public const int TamanoPorOmision = 10;
    public const int TamanoMaximo = 50;

    public IReadOnlyList<ErrorCampo> Validar(ListarCodigosCreadoraQuery q)
    {
        var e = new List<ErrorCampo>();
        if (q.Pagina is < 1) e.Add(new ErrorCampo("pagina", "La página debe ser 1 o mayor."));
        if (q.Tamano is < 1 or > TamanoMaximo) e.Add(new ErrorCampo("tamano", $"El tamaño debe estar entre 1 y {TamanoMaximo}."));
        return e;
    }
}

public sealed class ManejadorValidarCodigoCreadora(IRepositorioCodigosCreadora codigos, IContextoEjecucion contexto)
    : IQueryHandler<ValidarCodigoCreadoraQuery, ResultadoCasoDeUso<CodigoValidoDto>>
{
    public async ValueTask<ResultadoCasoDeUso<CodigoValidoDto>> Handle(ValidarCodigoCreadoraQuery q, CancellationToken cancelacion)
    {
        var codigo = CodigoCreadora.Normalizar(q.Codigo)!;
        return await codigos.EstaDisponibleAsync(codigo, cancelacion)
            ? ResultadoCasoDeUso<CodigoValidoDto>.Exito(new CodigoValidoDto(codigo))
            : ResultadoCasoDeUso<CodigoValidoDto>.Fallo(ErrorUniforme.DeValidacion([new ErrorCampo("codigo", MensajesCodigoCreadora.NoDisponible)], contexto.IdCorrelacion));
    }
}

public sealed class ManejadorCrearCodigoCreadora(IRepositorioCodigosCreadora codigos, TimeProvider reloj, IContextoEjecucion contexto)
    : ICommandHandler<CrearCodigoCreadoraComando, ResultadoCasoDeUso<CodigoCreadoraDto>>
{
    public async ValueTask<ResultadoCasoDeUso<CodigoCreadoraDto>> Handle(CrearCodigoCreadoraComando c, CancellationToken cancelacion)
    {
        var nuevo = CodigoCreadora.Crear(c.Solicitud.Codigo!, c.Solicitud.NombreCreadora!, reloj.GetUtcNow());
        if (await codigos.CrearAsync(nuevo, cancelacion)) return ResultadoCasoDeUso<CodigoCreadoraDto>.Exito(ADto(nuevo));
        return ResultadoCasoDeUso<CodigoCreadoraDto>.Fallo(new ErrorUniforme(TipoError.Conflicto, "codigo_creadora_duplicado", "Ese código ya existe.",
            new Dictionary<string, string[]> { ["codigo"] = ["Ese código ya existe."] }, contexto.IdCorrelacion));
    }

    internal static CodigoCreadoraDto ADto(CodigoCreadora c) => new(c.Codigo, c.NombreCreadora, c.Activo, c.CreadoUtc);
}

public sealed class ManejadorListarCodigosCreadora(IRepositorioCodigosCreadora codigos)
    : IQueryHandler<ListarCodigosCreadoraQuery, ResultadoCasoDeUso<PaginaCodigosCreadoraDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PaginaCodigosCreadoraDto>> Handle(ListarCodigosCreadoraQuery q, CancellationToken cancelacion)
    {
        var pagina = q.Pagina ?? 1;
        var tamano = q.Tamano ?? ValidadorListarCodigosCreadora.TamanoPorOmision;
        var (lista, total) = await codigos.ListarAsync(pagina, tamano, cancelacion);
        return ResultadoCasoDeUso<PaginaCodigosCreadoraDto>.Exito(new PaginaCodigosCreadoraDto([.. lista.Select(ManejadorCrearCodigoCreadora.ADto)], pagina, tamano, total));
    }
}
