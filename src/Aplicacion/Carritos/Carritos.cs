using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Dominio.Carritos;
using BlackHellHeim.Dominio.Disenos;
using Mediator;

namespace BlackHellHeim.Aplicacion.Carritos;

/// <summary>Opciones <c>Carrito__*</c>. El tope de cantidad no puede pasar de 10: es el máximo que acepta la restricción CHECK de la base.</summary>
public sealed class OpcionesCarrito
{
    public const int CantidadMaximaPermitida = 10;

    public int MaxLineas { get; set; } = 20;
    public int MaxCantidad { get; set; } = CantidadMaximaPermitida;

    public LimitesCarrito Limites => new(MaxLineas, MaxCantidad);

    public void Validar()
    {
        if (MaxLineas < 1) throw new InvalidOperationException("Carrito__MaxLineas debe ser 1 o mayor.");
        if (MaxCantidad is < 1 or > CantidadMaximaPermitida)
            throw new InvalidOperationException($"Carrito__MaxCantidad debe estar entre 1 y {CantidadMaximaPermitida}.");
    }
}

// --- DTO y solicitudes (contrato 024) ---
public sealed record LineaCarritoDto(
    string DisenoSlug, Guid VarianteId, string DisenoNombre, string Color, string Talla, int Cantidad, bool Disponible,
    decimal? PrecioUnitarioMxn, decimal? SubtotalMxn);

public sealed record CarritoDto(IReadOnlyList<LineaCarritoDto> Lineas, decimal TotalMxn);

public sealed record LineaOmitidaDto(string DisenoSlug, Guid VarianteId, string Motivo);

public sealed record FusionResultadoDto(CarritoDto Carrito, IReadOnlyList<LineaOmitidaDto> Omitidas);

public sealed class FijarLineaSolicitud
{
    public int? Cantidad { get; init; }
}

public sealed record LineaFusionSolicitud(string DisenoSlug, Guid VarianteId, int Cantidad);

public sealed class FusionarSolicitud
{
    public IReadOnlyList<LineaFusionSolicitud>? Lineas { get; init; }
}

// --- Puerto ---
/// <summary>Cómo está la pareja (diseño, variante) en el catálogo; el diseño se busca por slug en cualquier estado.</summary>
public sealed record ResolucionLinea(Guid? DisenoId, bool DisenoPublicado, bool VarianteExiste, bool VarianteActiva, bool ParExiste);

/// <summary>Datos de catálogo de una línea (incluye el costo base: nunca sale en un DTO).</summary>
public sealed record DetalleLinea(
    Guid DisenoId, Guid VarianteId, string DisenoSlug, string DisenoNombre, string Color, string Talla, decimal CostoBaseUsd, bool Disponible);

public interface IRepositorioCarritos
{
    /// <summary>Carrito de la usuaria con sus líneas, o null si aún no tiene.</summary>
    Task<Carrito?> ObtenerAsync(Guid usuarioId, CancellationToken cancelacion);

    /// <summary>El carrito existente o uno nuevo (sin guardar).</summary>
    Task<Carrito> ObtenerOCrearAsync(Guid usuarioId, CancellationToken cancelacion);

    /// <summary>false si otra petición ganó una restricción de unicidad (carrito o línea); en ese caso se descarta lo leído y el llamador reintenta.</summary>
    Task<bool> GuardarAsync(Carrito carrito, CancellationToken cancelacion);

    Task<ResolucionLinea> ResolverAsync(string disenoSlug, Guid varianteId, CancellationToken cancelacion);

    Task<IReadOnlyList<DetalleLinea>> DetallarAsync(IReadOnlyCollection<(Guid DisenoId, Guid VarianteId)> pares, CancellationToken cancelacion);

    Task VaciarAsync(Guid usuarioId, CancellationToken cancelacion);

    /// <summary>Id de la variante en el catálogo de Printful, por id local (para cotizar envíos; HU-26).</summary>
    Task<IReadOnlyDictionary<Guid, int>> IdsProveedorAsync(IReadOnlyCollection<Guid> varianteIds, CancellationToken cancelacion);
}

// --- Casos de uso ---
public sealed record ObtenerCarritoQuery(Guid UsuarioId) : IQuery<ResultadoCasoDeUso<CarritoDto>>;

public sealed record FijarLineaCarritoComando(Guid UsuarioId, string DisenoSlug, Guid VarianteId, int? Cantidad) : ICommand<ResultadoCasoDeUso<CarritoDto>>;

public sealed record VaciarCarritoComando(Guid UsuarioId) : ICommand<ResultadoCasoDeUso<bool>>;

public sealed record FusionarCarritoComando(Guid UsuarioId, IReadOnlyList<LineaFusionSolicitud>? Lineas) : ICommand<ResultadoCasoDeUso<FusionResultadoDto>>;

public sealed class ValidadorFijarLineaCarrito(OpcionesCarrito opciones) : IValidadorSolicitud<FijarLineaCarritoComando>
{
    public IReadOnlyList<ErrorCampo> Validar(FijarLineaCarritoComando c)
    {
        if (c.Cantidad is not { } n) return [new ErrorCampo("cantidad", "La cantidad es obligatoria.")];
        return n < 0 || n > opciones.MaxCantidad ? [new ErrorCampo("cantidad", $"La cantidad debe estar entre 0 y {opciones.MaxCantidad}.")] : [];
    }
}

public sealed class ValidadorFusionarCarrito(OpcionesCarrito opciones) : IValidadorSolicitud<FusionarCarritoComando>
{
    public IReadOnlyList<ErrorCampo> Validar(FusionarCarritoComando c) => c.Lineas switch
    {
        null => [new ErrorCampo("lineas", "La lista de líneas es obligatoria.")],
        var l when l.Count > opciones.MaxLineas => [new ErrorCampo("lineas", $"No se pueden fusionar más de {opciones.MaxLineas} líneas.")],
        var l when l.Any(x => x is null || string.IsNullOrWhiteSpace(x.DisenoSlug)) => [new ErrorCampo("lineas", "Cada línea necesita disenoSlug.")],
        _ => []
    };
}

/// <summary>Motivos estables con los que se rechaza una pareja (diseño, variante).</summary>
internal static class MotivosLinea
{
    public static (string Campo, string Motivo, string Mensaje)? Rechazo(ResolucionLinea r) => r switch
    {
        { DisenoId: null } => ("disenoSlug", "diseno_inexistente", "No existe un diseño con ese slug."),
        { DisenoPublicado: false } => ("disenoSlug", "diseno_no_publicado", "El diseño no está publicado."),
        { VarianteExiste: false } => ("varianteId", "variante_inexistente", "No existe una variante con ese id."),
        { VarianteActiva: false } => ("varianteId", "variante_inactiva", "La variante no está activa."),
        { ParExiste: false } => ("varianteId", "variante_no_pertenece_al_diseno", "La variante no pertenece a ese diseño."),
        _ => null
    };

    public static string Normalizar(string slug) => slug.Trim().ToLowerInvariant();
}

internal static class ConstructorCarrito
{
    public const int Intentos = 3;

    /// <summary>Arma el DTO con precios del servidor; null si hace falta el tipo de cambio y no hay.</summary>
    public static async Task<CarritoDto?> ArmarAsync(
        IRepositorioCarritos repo, Carrito? carrito, Func<Task<ICalculoDePrecios?>> calculo, CancellationToken cancelacion)
    {
        if (carrito is null || carrito.Lineas.Count == 0) return new CarritoDto([], 0m);
        var detalles = await repo.DetallarAsync([.. carrito.Lineas.Select(l => (l.DisenoId, l.VarianteId))], cancelacion);
        var cantidades = carrito.Lineas.ToDictionary(l => (l.DisenoId, l.VarianteId), l => (int)l.Cantidad);
        ICalculoDePrecios? precios = null;
        if (detalles.Any(d => d.Disponible))
        {
            precios = await calculo();
            if (precios is null) return null;
        }

        var lineas = detalles.OrderBy(d => d.DisenoNombre, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Color).ThenBy(d => d.Talla).Select(d =>
        {
            var cantidad = cantidades[(d.DisenoId, d.VarianteId)];
            var unitario = d.Disponible ? precios!.Calcular(d.CostoBaseUsd).PrecioFinalMxn : (decimal?)null;
            return new LineaCarritoDto(d.DisenoSlug, d.VarianteId, d.DisenoNombre, d.Color, d.Talla, cantidad, d.Disponible, unitario, unitario * cantidad);
        }).ToList();
        return new CarritoDto(lineas, lineas.Sum(l => l.SubtotalMxn ?? 0m));
    }
}

public sealed class ManejadorObtenerCarrito(IRepositorioCarritos repo, ICalculadoraPrecios precios, IContextoEjecucion contexto)
    : IQueryHandler<ObtenerCarritoQuery, ResultadoCasoDeUso<CarritoDto>>
{
    public async ValueTask<ResultadoCasoDeUso<CarritoDto>> Handle(ObtenerCarritoQuery q, CancellationToken cancelacion)
    {
        var carrito = await repo.ObtenerAsync(q.UsuarioId, cancelacion);
        var dto = await ConstructorCarrito.ArmarAsync(repo, carrito, () => precios.PrepararAsync(cancelacion), cancelacion);
        return dto is null
            ? ResultadoCasoDeUso<CarritoDto>.Fallo(ErrorUniforme.TipoCambioNoDisponible(contexto.IdCorrelacion))
            : ResultadoCasoDeUso<CarritoDto>.Exito(dto);
    }
}

public sealed class ManejadorVaciarCarrito(IRepositorioCarritos repo) : ICommandHandler<VaciarCarritoComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(VaciarCarritoComando c, CancellationToken cancelacion)
    {
        await repo.VaciarAsync(c.UsuarioId, cancelacion);
        return ResultadoCasoDeUso<bool>.Exito(true);
    }
}

public sealed class ManejadorFijarLineaCarrito(
    IRepositorioCarritos repo, ICalculadoraPrecios precios, OpcionesCarrito opciones, TimeProvider reloj, IContextoEjecucion contexto)
    : ICommandHandler<FijarLineaCarritoComando, ResultadoCasoDeUso<CarritoDto>>
{
    public async ValueTask<ResultadoCasoDeUso<CarritoDto>> Handle(FijarLineaCarritoComando c, CancellationToken cancelacion)
    {
        // El tipo de cambio se pide antes de tocar nada: sin él responde 503 y el carrito no cambia.
        var calculo = await precios.PrepararAsync(cancelacion);
        if (calculo is null) return Fallo(ErrorUniforme.TipoCambioNoDisponible(contexto.IdCorrelacion));

        var cantidad = c.Cantidad ?? 0;
        var resolucion = await repo.ResolverAsync(MotivosLinea.Normalizar(c.DisenoSlug), c.VarianteId, cancelacion);
        // Para quitar una línea basta con que el diseño exista (una línea no disponible debe poder eliminarse); para fijarla debe ser válida.
        if (cantidad > 0 && MotivosLinea.Rechazo(resolucion) is var (campo, _, mensaje))
            return Fallo(ErrorUniforme.DeValidacion([new ErrorCampo(campo, mensaje)], contexto.IdCorrelacion));

        for (var intento = 0; intento < ConstructorCarrito.Intentos; intento++)
        {
            var existente = cantidad == 0 ? await repo.ObtenerAsync(c.UsuarioId, cancelacion) : null;
            if (cantidad == 0 && (existente is null || resolucion.DisenoId is null)) return await Responder(existente, calculo, cancelacion);

            var carrito = existente ?? await repo.ObtenerOCrearAsync(c.UsuarioId, cancelacion);
            try
            {
                carrito.Fijar(resolucion.DisenoId!.Value, c.VarianteId, cantidad, opciones.Limites, reloj.GetUtcNow());
            }
            catch (ReglaDeNegocioException e)
            {
                return Fallo(ErrorUniforme.DeValidacion([new ErrorCampo(e.Codigo == "limite_lineas" ? "lineas" : "cantidad", e.Message)], contexto.IdCorrelacion));
            }

            if (await repo.GuardarAsync(carrito, cancelacion)) return await Responder(carrito, calculo, cancelacion);
        }

        return Fallo(ErrorUniforme.Conflicto("El carrito cambió al mismo tiempo desde otra solicitud. Vuelve a intentarlo.", contexto.IdCorrelacion));
    }

    private async Task<ResultadoCasoDeUso<CarritoDto>> Responder(Carrito? carrito, ICalculoDePrecios calculo, CancellationToken cancelacion) =>
        ResultadoCasoDeUso<CarritoDto>.Exito((await ConstructorCarrito.ArmarAsync(repo, carrito, () => Task.FromResult<ICalculoDePrecios?>(calculo), cancelacion))!);

    private static ResultadoCasoDeUso<CarritoDto> Fallo(ErrorUniforme e) => ResultadoCasoDeUso<CarritoDto>.Fallo(e);
}

public sealed class ManejadorFusionarCarrito(
    IRepositorioCarritos repo, ICalculadoraPrecios precios, OpcionesCarrito opciones, TimeProvider reloj, IContextoEjecucion contexto)
    : ICommandHandler<FusionarCarritoComando, ResultadoCasoDeUso<FusionResultadoDto>>
{
    private sealed record Valida(int Indice, LineaFusionSolicitud Linea, string Slug, Guid DisenoId);

    public async ValueTask<ResultadoCasoDeUso<FusionResultadoDto>> Handle(FusionarCarritoComando c, CancellationToken cancelacion)
    {
        var calculo = await precios.PrepararAsync(cancelacion);
        if (calculo is null) return ResultadoCasoDeUso<FusionResultadoDto>.Fallo(ErrorUniforme.TipoCambioNoDisponible(contexto.IdCorrelacion));

        // Cada línea se valida una sola vez; las inválidas se omiten sin impedir el resto.
        var omitidasBase = new List<(int Indice, LineaOmitidaDto Dto)>();
        var validas = new List<Valida>();
        var lineas = c.Lineas ?? [];
        for (var i = 0; i < lineas.Count; i++)
        {
            var l = lineas[i];
            var slug = MotivosLinea.Normalizar(l.DisenoSlug);
            if (l.Cantidad < 1 || l.Cantidad > opciones.MaxCantidad)
            {
                omitidasBase.Add((i, new LineaOmitidaDto(slug, l.VarianteId, "cantidad_invalida")));
                continue;
            }

            var resolucion = await repo.ResolverAsync(slug, l.VarianteId, cancelacion);
            if (MotivosLinea.Rechazo(resolucion) is var (_, motivo, _)) omitidasBase.Add((i, new LineaOmitidaDto(slug, l.VarianteId, motivo)));
            else validas.Add(new Valida(i, l, slug, resolucion.DisenoId!.Value));
        }

        for (var intento = 0; intento < ConstructorCarrito.Intentos; intento++)
        {
            var carrito = await repo.ObtenerOCrearAsync(c.UsuarioId, cancelacion);
            var omitidas = new List<(int Indice, LineaOmitidaDto Dto)>(omitidasBase);
            foreach (var v in validas)
            {
                try
                {
                    carrito.Sumar(v.DisenoId, v.Linea.VarianteId, v.Linea.Cantidad, opciones.Limites, reloj.GetUtcNow());
                }
                catch (ReglaDeNegocioException)
                {
                    omitidas.Add((v.Indice, new LineaOmitidaDto(v.Slug, v.Linea.VarianteId, "limite_lineas")));
                }
            }

            if (!await repo.GuardarAsync(carrito, cancelacion)) continue;
            var dto = (await ConstructorCarrito.ArmarAsync(repo, carrito, () => Task.FromResult<ICalculoDePrecios?>(calculo), cancelacion))!;
            return ResultadoCasoDeUso<FusionResultadoDto>.Exito(new FusionResultadoDto(dto, [.. omitidas.OrderBy(o => o.Indice).Select(o => o.Dto)]));
        }

        return ResultadoCasoDeUso<FusionResultadoDto>.Fallo(
            ErrorUniforme.Conflicto("El carrito cambió al mismo tiempo desde otra solicitud. Vuelve a intentarlo.", contexto.IdCorrelacion));
    }
}
