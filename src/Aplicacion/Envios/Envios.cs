using System.Text.RegularExpressions;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Precios;
using Mediator;

namespace BlackHellHeim.Aplicacion.Envios;

/// <summary>Opciones <c>Envio__*</c>: el aviso aduanal se da por hecho hasta confirmarlo con la cuenta real de Printful.</summary>
public sealed class OpcionesEnvio
{
    public const string TextoAviso =
        "Tu envío podría generar cargos aduanales o impuestos de importación que paga quien lo recibe y que no están incluidos en este costo.";

    public bool AvisoAduanal { get; set; } = true;
    public int MinutosCache { get; set; } = 5;

    public void Validar()
    {
        if (MinutosCache is < 0 or > 60) throw new InvalidOperationException("Envio__MinutosCache debe estar entre 0 (sin caché) y 60.");
    }
}

// --- DTO y solicitudes (contrato 026) ---
/// <summary>El estado es opcional en la cotización (no se envía a Printful); se conserva para el domicilio del pedido (HU-30).</summary>
public sealed record DomicilioEnvioSolicitud(string? Ciudad, string? CodigoPostal, string? Estado = null);

public sealed record LineaCotizarSolicitud(string? DisenoSlug, Guid VarianteId, int Cantidad);

public sealed class CotizarEnvioSolicitud
{
    /// <summary>Nunca nulo en el esquema: si falta, se valida cada campo; un <c>null</c> explícito lo atrapa el validador.</summary>
    public DomicilioEnvioSolicitud Domicilio { get; init; } = new(null, null);
    public IReadOnlyList<LineaCotizarSolicitud>? Lineas { get; init; }
}

public sealed record MetodoEnvioDto(string Id, string Nombre, int DiasMinimos, int DiasMaximos, int CostoMxn, string? AvisoAduanal);

/// <summary>Caché corta de las tarifas del proveedor (sin convertir) por huella de domicilio y líneas.</summary>
public interface ICacheCotizacionesEnvio
{
    bool TryGet(string clave, out IReadOnlyList<TarifaProveedor>? tarifas);

    void Set(string clave, IReadOnlyList<TarifaProveedor> tarifas, TimeSpan duracion);
}

public sealed record CotizarEnvioComando(CotizarEnvioSolicitud Solicitud) : ICommand<ResultadoCasoDeUso<IReadOnlyList<MetodoEnvioDto>>>;

public sealed partial class ValidadorCotizarEnvio(OpcionesCarrito opciones) : IValidadorSolicitud<CotizarEnvioComando>
{
    [GeneratedRegex(@"^[0-9]{5}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    internal static partial Regex CincoDigitos();

    public IReadOnlyList<ErrorCampo> Validar(CotizarEnvioComando c)
    {
        var errores = new List<ErrorCampo>();
        var d = c.Solicitud.Domicilio;
        if (d is null) errores.Add(new ErrorCampo("domicilio", "El domicilio es obligatorio."));
        else
        {
            if (string.IsNullOrWhiteSpace(d.Ciudad)) errores.Add(new ErrorCampo("domicilio.ciudad", "La ciudad es obligatoria."));
            if (d.CodigoPostal is null || !CincoDigitos().IsMatch(d.CodigoPostal))
                errores.Add(new ErrorCampo("domicilio.codigoPostal", "El código postal debe tener cinco dígitos."));
        }

        var lineas = c.Solicitud.Lineas;
        if (lineas is null || lineas.Count == 0) errores.Add(new ErrorCampo("lineas", "Se necesita al menos una línea."));
        else if (lineas.Count > opciones.MaxLineas) errores.Add(new ErrorCampo("lineas", $"No se pueden cotizar más de {opciones.MaxLineas} líneas."));
        else
        {
            for (var i = 0; i < lineas.Count; i++)
            {
                var l = lineas[i];
                if (l is null || string.IsNullOrWhiteSpace(l.DisenoSlug)) errores.Add(new ErrorCampo($"lineas[{i}].disenoSlug", "El diseño es obligatorio."));
                else if (l.Cantidad < 1 || l.Cantidad > opciones.MaxCantidad)
                    errores.Add(new ErrorCampo($"lineas[{i}].cantidad", $"La cantidad debe estar entre 1 y {opciones.MaxCantidad}."));
            }
        }

        return errores;
    }
}

/// <summary>
/// Cotiza el envío: valida las líneas con la misma resolución que el carrito (<see cref="MotivosLinea"/>), traduce a ids de Printful,
/// consulta al proveedor (con caché corta) y convierte a MXN con el tipo de cambio y el colchón de HU-20. Nada se persiste.
/// </summary>
public static partial class NombresEnvio
{
    [GeneratedRegex(@"\s*\(Estimated delivery:[^)]*\)", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Fecha();

    /// <summary>Nombre por id conocido; si no, el de Printful sin el paréntesis de fechas (los días van en sus campos).</summary>
    public static string Traducir(string id, string nombreProveedor) => id switch
    {
        "STANDARD" => "Envío estándar",
        "STANDARD_CARBON_OFFSET" => "Envío estándar con compensación de CO₂",
        _ => Fecha().Replace(nombreProveedor, "").Trim()
    };
}

public sealed class ManejadorCotizarEnvio(
    IRepositorioCarritos repo, IProveedorImpresion proveedor, ICalculadoraPrecios precios, ICacheCotizacionesEnvio cache,
    OpcionesEnvio opciones, IContextoEjecucion contexto)
    : ICommandHandler<CotizarEnvioComando, ResultadoCasoDeUso<IReadOnlyList<MetodoEnvioDto>>>
{
    public async ValueTask<ResultadoCasoDeUso<IReadOnlyList<MetodoEnvioDto>>> Handle(CotizarEnvioComando c, CancellationToken cancelacion)
    {
        var domicilio = c.Solicitud.Domicilio;
        var lineas = c.Solicitud.Lineas!;

        // 1. Catálogo: todo se rechaza con 400 antes de tocar a Printful ni al tipo de cambio.
        var validas = new List<(Guid Diseno, Guid Variante, int Cantidad)>();
        for (var i = 0; i < lineas.Count; i++)
        {
            var resolucion = await repo.ResolverAsync(MotivosLinea.Normalizar(lineas[i].DisenoSlug!), lineas[i].VarianteId, cancelacion);
            if (MotivosLinea.Rechazo(resolucion) is var (campo, _, mensaje))
                return Fallo(ErrorUniforme.DeValidacion([new ErrorCampo($"lineas[{i}].{campo}", mensaje)], contexto.IdCorrelacion));
            validas.Add((resolucion.DisenoId!.Value, lineas[i].VarianteId, lineas[i].Cantidad));
        }

        // La pareja (diseño, variante) repetida es una sola línea; el mismo varianteId en dos diseños son dos líneas.
        var porPareja = validas.GroupBy(v => (v.Diseno, v.Variante)).Select(g => (g.Key.Variante, Cantidad: g.Sum(x => x.Cantidad))).ToList();
        var ids = await repo.IdsProveedorAsync([.. porPareja.Select(p => p.Variante).Distinct()], cancelacion);
        var items = porPareja.Select(p => new LineaCotizacion(ids[p.Variante], p.Cantidad)).OrderBy(l => l.VarianteIdProveedor).ThenBy(l => l.Cantidad).ToList();

        // 2. Sin tipo de cambio no se cotiza (ni siquiera con una cotización en caché): nunca se inventa un costo.
        var calculo = await precios.PrepararAsync(cancelacion);
        if (calculo is null) return Fallo(ErrorUniforme.TipoCambioNoDisponible(contexto.IdCorrelacion));

        // 3. Proveedor, con caché por huella de domicilio y líneas (las fallas no se guardan).
        var ciudad = domicilio.Ciudad!.Trim();
        var clave = $"envio|{domicilio.CodigoPostal}|{ciudad.ToLowerInvariant()}|{string.Join(',', items.Select(l => $"{l.VarianteIdProveedor}x{l.Cantidad}"))}";
        if (!cache.TryGet(clave, out var tarifas) || tarifas is null)
        {
            tarifas = await proveedor.CotizarEnvioAsync(new SolicitudCotizacion("MX", ciudad, domicilio.CodigoPostal!, items), cancelacion);
            if (opciones.MinutosCache > 0) cache.Set(clave, tarifas, TimeSpan.FromMinutes(opciones.MinutosCache));
        }

        // 4. Conversión: ceil(importeUsd × tipoCambio × (1 + colchón)), sin margen ni comisión.
        var metodos = new List<MetodoEnvioDto>();
        foreach (var t in tarifas)
        {
            if (!t.Moneda.Equals("USD", StringComparison.OrdinalIgnoreCase)) return Fallo(ErrorUniforme.ProveedorFallo(contexto.IdCorrelacion));
            var p = calculo.Calcular(t.Importe);
            var costo = (int)Math.Ceiling(t.Importe * p.TipoCambio * (1 + p.ColchonCambiario));
            metodos.Add(new MetodoEnvioDto(t.Id, NombresEnvio.Traducir(t.Id, t.Nombre), t.DiasMinimos, t.DiasMaximos, costo, opciones.AvisoAduanal ? OpcionesEnvio.TextoAviso : null));
        }

        return ResultadoCasoDeUso<IReadOnlyList<MetodoEnvioDto>>.Exito([.. metodos.OrderBy(m => m.CostoMxn).ThenBy(m => m.DiasMaximos).ThenBy(m => m.Id, StringComparer.Ordinal)]);
    }

    private static ResultadoCasoDeUso<IReadOnlyList<MetodoEnvioDto>> Fallo(ErrorUniforme e) => ResultadoCasoDeUso<IReadOnlyList<MetodoEnvioDto>>.Fallo(e);
}
