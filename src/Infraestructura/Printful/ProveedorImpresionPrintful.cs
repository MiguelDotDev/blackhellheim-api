using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Registro;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Mockups;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlackHellHeim.Infraestructura.Printful;

/// <summary>Adaptador HTTP de la API v2 de catálogo de Printful (rutas verificadas el 2026-11-11, T002).</summary>
public sealed partial class ProveedorImpresionPrintful(
    HttpClient http, IOptions<OpcionesPrintful> opciones, IMemoryCache cache, TimeProvider reloj, IContextoEjecucion contexto,
    OpcionesMockups? mockups = null, ILogger<ProveedorImpresionPrintful>? log = null)
    : IProveedorImpresion
{
    private readonly OpcionesPrintful _opciones = opciones.Value;
    private readonly OpcionesMockups _mockups = mockups ?? new OpcionesMockups();

    // Mockups (HU-21): crear, consultar y descargar verificados con Printful v2 real el 30-nov-2026; ver specs/021-mockups-asincronos/investigacion.md.
    public async Task<string> CrearTareaMockupAsync(SolicitudMockup solicitud, CancellationToken cancelacion)
    {
        var cuerpo = new
        {
            format = "png",
            products = solicitud.Productos.Select(p => new
            {
                source = "catalog",
                catalog_product_id = p.ProductoId,
                catalog_variant_ids = p.VarianteIds,
                placements = new[]
                {
                    new
                    {
                        placement = solicitud.Posicion,
                        technique = solicitud.Tecnica,
                        layers = new[] { new { type = "file", url = solicitud.ArteUrl } }
                    }
                }
            })
        };
        var raiz = await ObtenerAsync("/v2/mockup-tasks", cancelacion, HttpMethod.Post, System.Net.Http.Json.JsonContent.Create(cuerpo), deTienda: true);
        var primero = raiz is null ? default : Datos(raiz.Value).FirstOrDefault();
        var id = primero.ValueKind == JsonValueKind.Object && primero.TryGetProperty("id", out var i)
            ? i.ValueKind == JsonValueKind.String ? i.GetString() : i.ValueKind == JsonValueKind.Number ? i.GetRawText() : null
            : null;
        return string.IsNullOrWhiteSpace(id) || id.Length > 60 ? throw Fallo() : id;
    }

    public async Task<ResultadoTareaMockup?> ConsultarTareaMockupAsync(string tareaId, CancellationToken cancelacion)
    {
        var raiz = await ObtenerAsync($"/v2/mockup-tasks?id={Uri.EscapeDataString(tareaId)}", cancelacion, deTienda: true);
        var t = raiz is null ? default : Datos(raiz.Value).FirstOrDefault();
        if (t.ValueKind != JsonValueKind.Object) return null;
        var estado = Texto(t, "status").ToLowerInvariant() switch
        {
            "completed" => EstadoMockupProveedor.Completada,
            "failed" => EstadoMockupProveedor.Fallida,
            _ => EstadoMockupProveedor.Pendiente
        };
        var motivo = t.TryGetProperty("failure_reasons", out var f) && f.ValueKind is JsonValueKind.Array or JsonValueKind.Object
            ? MotivoLegible(f) : null;
        var mockups = new List<MockupGenerado>();
        if (t.TryGetProperty("catalog_variant_mockups", out var porVariante) && porVariante.ValueKind == JsonValueKind.Array)
        {
            foreach (var v in porVariante.EnumerateArray())
            {
                if (!v.TryGetProperty("catalog_variant_id", out var vid) || vid.ValueKind != JsonValueKind.Number
                    || !v.TryGetProperty("mockups", out var lista) || lista.ValueKind != JsonValueKind.Array) continue;
                foreach (var m in lista.EnumerateArray())
                {
                    if (Uri.TryCreate(Texto(m, "mockup_url"), UriKind.Absolute, out var url))
                        mockups.Add(new MockupGenerado(vid.GetInt32(), Texto(m, "placement"), url));
                }
            }
        }

        return new ResultadoTareaMockup(tareaId, estado, motivo, mockups);
    }

    /// <summary>"tipo: detalle; ..." a partir de failure_reasons[{type,detail}]; si no tienen esa forma, el JSON crudo.</summary>
    private static string MotivoLegible(JsonElement f)
    {
        // El detalle puede repetir la URL enviada: se quita la consulta para no persistir firmas ni tokens.
        var partes = (f.ValueKind == JsonValueKind.Array ? f.EnumerateArray().ToList() : [f])
            .Select(r => Texto(r, "type") is { Length: > 0 } tipo ? $"{tipo}: {Texto(r, "detail")}".TrimEnd(' ', ':') : r.GetRawText())
            .Select(QuitarConsultas);
        return string.Join("; ", partes);
    }

    // Parte de "//": cubre cualquier esquema (en mayúsculas o no) y las URL sin esquema.
    [GeneratedRegex(@"(//[^\s""'?]+)\?[^\s""']*", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex UrlConConsulta();

    private static string QuitarConsultas(string texto)
    {
        try
        {
            return UrlConConsulta().Replace(texto, "$1");
        }
        catch (RegexMatchTimeoutException)
        {
            return "motivo omitido: no se pudo depurar a tiempo"; // sin depurar no se persiste: puede llevar firmas
        }
    }

    /// <summary>
    /// Tarifas de envío (HU-26): <c>POST /v2/shipping-rates</c>, según la documentación v2 (leída el 2026-12-01; research.md de la 026).
    /// Solo <c>country_code</c> es obligatorio en el destinatario (MX no exige <c>state_code</c>); los importes llegan como cadena. Verificado con Printful real (T003).
    /// </summary>
    public async Task<IReadOnlyList<TarifaProveedor>> CotizarEnvioAsync(SolicitudCotizacion solicitud, CancellationToken cancelacion)
    {
        var cuerpo = new
        {
            recipient = new { country_code = solicitud.Pais, city = solicitud.Ciudad, zip = solicitud.CodigoPostal },
            order_items = solicitud.Lineas.Select(l => new { source = "catalog", catalog_variant_id = l.VarianteIdProveedor, quantity = l.Cantidad }),
            currency = "USD"
        };
        var raiz = await ObtenerAsync("/v2/shipping-rates", cancelacion, HttpMethod.Post, System.Net.Http.Json.JsonContent.Create(cuerpo), deTienda: true,
            sinResultado: texto => texto.Contains("No rates could be calculated", StringComparison.OrdinalIgnoreCase));
        if (raiz is null) throw Fallo(); // 404: tienda no encontrada o sin acceso, no «sin métodos»

        var tarifas = new List<TarifaProveedor>();
        foreach (var t in Datos(raiz.Value))
        {
            var moneda = Texto(t, "currency");
            if (!moneda.Equals("USD", StringComparison.OrdinalIgnoreCase)) throw Fallo(); // sin conversión inventada: igual que el catálogo
            // Printful omite los días cuando no hay estimación; una tarifa sin días, sin id o con importe no válido no se muestra ni se inventa.
            if (!decimal.TryParse(Texto(t, "rate"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var importe)
                || importe < 0
                || Texto(t, "shipping") is not { Length: > 0 } id
                || !t.TryGetProperty("min_delivery_days", out var min) || !min.TryGetInt32(out var dMin)
                || !t.TryGetProperty("max_delivery_days", out var max) || !max.TryGetInt32(out var dMax))
            {
                continue;
            }

            tarifas.Add(new TarifaProveedor(id, Texto(t, "shipping_method_name").Trim(), importe, "USD", dMin, dMax));
        }

        return tarifas;
    }

    // Pedidos (HU-30): rutas y campos según el OpenAPI v2 de Printful (leído el 2026-12-02; research.md de la 030). NO verificados con token real.
    public async Task<PedidoProveedor?> ObtenerPedidoPorExternalIdAsync(string externalId, CancellationToken cancelacion)
    {
        var raiz = await ObtenerAsync($"/v2/orders/@{Uri.EscapeDataString(externalId)}", cancelacion, deTienda: true, silenciar404: true);
        return raiz is null ? null : LeerPedido(raiz.Value);
    }

    public async Task<PedidoProveedor> CrearPedidoBorradorAsync(SolicitudPedidoProveedor solicitud, CancellationToken cancelacion)
    {
        var d = solicitud.Destinatario;
        var cuerpo = new
        {
            external_id = solicitud.ExternalId,
            shipping = solicitud.MetodoEnvio,
            recipient = new { name = d.Nombre, address1 = d.Direccion, city = d.Ciudad, state_name = d.NombreEstado, country_code = d.Pais, zip = d.CodigoPostal, phone = d.Telefono },
            order_items = solicitud.Lineas.Select(l => new
            {
                source = "catalog",
                catalog_variant_id = l.VarianteIdProveedor,
                quantity = l.Cantidad,
                placements = new[] { new { placement = l.Posicion, technique = l.Tecnica, layers = new[] { new { type = "file", url = l.ArteUrl } } } }
            })
        };
        // La API v2 no admite crear confirmado: nace en draft y no se cobra hasta confirmar.
        var raiz = await ObtenerAsync("/v2/orders", cancelacion, HttpMethod.Post, System.Net.Http.Json.JsonContent.Create(cuerpo), deTienda: true, noRepetible: true,
            alRechazar: texto => new PedidoRechazadoException("Printful rechazó el pedido: " + TextoRegistro.Limpiar(QuitarConsultas(texto), 250)));
        return raiz is null ? throw Fallo() : LeerPedido(raiz.Value);
    }

    public async Task ConfirmarPedidoAsync(string externalId, CancellationToken cancelacion)
    {
        // Cualquier rechazo es temporal: Printful no confirma mientras calcula costos.
        if (await ObtenerAsync($"/v2/orders/@{Uri.EscapeDataString(externalId)}/confirmation", cancelacion, HttpMethod.Post, deTienda: true) is null)
            throw Fallo();
    }

    private PedidoProveedor LeerPedido(JsonElement raiz)
    {
        var p = Contenido(raiz);
        return p.ValueKind == JsonValueKind.Object && p.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number
            && Texto(p, "status") is { Length: > 0 } estado
            ? new PedidoProveedor(id.GetRawText(), estado.ToLowerInvariant()) : throw Fallo();
    }

    public async Task<byte[]?> DescargarImagenAsync(Uri url, long maxBytes, CancellationToken cancelacion)
    {
        if (url.Scheme != Uri.UriSchemeHttps || !_mockups.HostsDescargaPermitidos.Contains(url.Host, StringComparer.OrdinalIgnoreCase))
            return null;
        // Sin Authorization: el token de Printful nunca viaja al CDN.
        using var solicitud = new HttpRequestMessage(HttpMethod.Get, url);
        HttpResponseMessage respuesta;
        try
        {
            respuesta = await http.SendAsync(solicitud, HttpCompletionOption.ResponseHeadersRead, cancelacion);
        }
        catch (TimeoutException)
        {
            throw new ExcepcionCasoDeUso(ErrorUniforme.ProveedorTiempoAgotado(contexto.IdCorrelacion));
        }
        catch (HttpRequestException)
        {
            throw Fallo();
        }

        using (respuesta)
        {
            if (!respuesta.IsSuccessStatusCode) throw Fallo(); // p. ej. URL temporal caducada: transitorio
            if (respuesta.Content.Headers.ContentLength > maxBytes) return null;
            await using var flujo = await respuesta.Content.ReadAsStreamAsync(cancelacion);
            using var memoria = new MemoryStream();
            var buffer = new byte[81920];
            int n;
            while ((n = await flujo.ReadAsync(buffer, cancelacion)) > 0)
            {
                if (memoria.Length + n > maxBytes) return null;
                memoria.Write(buffer, 0, n);
            }

            return memoria.ToArray();
        }
    }

    public Task<IReadOnlyList<ProductoPrintfulDto>> ListarProductosAsync(
        string categoria, int pagina, int tamano, CancellationToken cancelacion) =>
        Cacheado($"productos|{categoria}|{pagina}|{tamano}", async () =>
        {
            // "playeras" y los ids numéricos se filtran en Printful (category_ids), antes de paginar.
            var ids = categoria.Equals("playeras", StringComparison.OrdinalIgnoreCase)
                ? string.Join(',', _opciones.CategoriasPlayeras)
                : categoria.All(c => char.IsAsciiDigit(c) || c == ',') ? categoria : null;
            var ruta = $"/v2/catalog-products?limit={tamano}&offset={(pagina - 1) * tamano}"
                + (ids is null ? "" : $"&category_ids={ids}");
            var raiz = await ObtenerAsync(ruta, cancelacion);
            if (raiz is null) return [];
            // shortcut: texto libre se filtra en memoria tras paginar (puede dar páginas vacías); usar ids de categoría.
            return (IReadOnlyList<ProductoPrintfulDto>)Datos(raiz.Value).Select(Producto)
                .Where(p => ids is not null || p.Tipo.Contains(categoria, StringComparison.OrdinalIgnoreCase))
                .ToList();
        });

    public async Task<ProductoPrintfulDto?> ObtenerProductoAsync(int id, CancellationToken cancelacion)
    {
        var clave = $"producto|{id}";
        if (cache.TryGetValue(clave, out ProductoPrintfulDto? guardado)) return guardado;
        var raiz = await ObtenerAsync($"/v2/catalog-products/{id}", cancelacion);
        if (raiz is null) return null;
        var producto = Producto(Contenido(raiz.Value));
        cache.Set(clave, producto, TimeSpan.FromMinutes(_opciones.MinutosCache));
        return producto;
    }

    public async Task<IReadOnlyList<VariantePrintfulDto>?> ListarVariantesAsync(
        int productoId, string tecnica, string pais, CancellationToken cancelacion)
    {
        var clave = $"variantes|{productoId}|{tecnica}|{pais}";
        if (cache.TryGetValue(clave, out IReadOnlyList<VariantePrintfulDto>? guardado)) return guardado;

        var variantes = await ObtenerAsync($"/v2/catalog-products/{productoId}/catalog-variants?limit=100", cancelacion);
        if (variantes is null) return null;
        var disponibilidad = await ObtenerAsync($"/v2/catalog-products/{productoId}/availability?limit=100", cancelacion);
        var precios = await ObtenerAsync($"/v2/catalog-products/{productoId}/prices", cancelacion);

        var regiones = _opciones.RegionesPorPais.TryGetValue(pais, out var r) ? r : ["worldwide"];
        var porVariante = Datos(disponibilidad ?? default).ToDictionary(
            d => d.GetProperty("catalog_variant_id").GetInt32(), d => d);
        var costos = CostosPorVariante(precios, tecnica);

        var resultado = new List<VariantePrintfulDto>();
        foreach (var v in Datos(variantes.Value))
        {
            var id = v.GetProperty("id").GetInt32();
            if (!porVariante.TryGetValue(id, out var disp) || !costos.TryGetValue(id, out var costo)
                || !DisponiblePara(disp, tecnica, regiones))
            {
                continue;
            }

            resultado.Add(new VariantePrintfulDto(id, productoId, Texto(v, "color"), Texto(v, "color_code"),
                Texto(v, "size"), costo, tecnica, true));
        }

        cache.Set(clave, (IReadOnlyList<VariantePrintfulDto>)resultado, TimeSpan.FromMinutes(_opciones.MinutosCache));
        return resultado;
    }

    private static bool DisponiblePara(JsonElement disponibilidad, string tecnica, string[] regiones) =>
        disponibilidad.TryGetProperty("techniques", out var tecnicas)
        && tecnicas.EnumerateArray().Any(t =>
            string.Equals(Texto(t, "technique"), tecnica, StringComparison.OrdinalIgnoreCase)
            && t.TryGetProperty("selling_regions", out var zonas)
            && zonas.EnumerateArray().Any(z => regiones.Contains(Texto(z, "name"))
                && !string.Equals(Texto(z, "availability"), "not_available", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Texto(z, "availability"), "discontinued", StringComparison.OrdinalIgnoreCase)));

    private Dictionary<int, decimal> CostosPorVariante(JsonElement? precios, string tecnica)
    {
        var costos = new Dictionary<int, decimal>();
        if (precios is null) return costos;
        var contenido = Contenido(precios.Value);
        if (Texto(contenido, "currency") is { Length: > 0 } moneda && !moneda.Equals("USD", StringComparison.OrdinalIgnoreCase))
        {
            throw Fallo();
        }

        if (!contenido.TryGetProperty("variants", out var variantes)) return costos;
        foreach (var v in variantes.EnumerateArray())
        {
            foreach (var t in v.GetProperty("techniques").EnumerateArray())
            {
                if (string.Equals(Texto(t, "technique_key"), tecnica, StringComparison.OrdinalIgnoreCase)
                    && decimal.TryParse(Texto(t, "price"), System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture, out var precio))
                {
                    costos[v.GetProperty("id").GetInt32()] = precio;
                }
            }
        }

        return costos;
    }

    private async Task<IReadOnlyList<T>> Cacheado<T>(string clave, Func<Task<IReadOnlyList<T>>> obtener)
    {
        if (cache.TryGetValue(clave, out IReadOnlyList<T>? guardado) && guardado is not null) return guardado;
        var valor = await obtener();
        cache.Set(clave, valor, TimeSpan.FromMinutes(_opciones.MinutosCache));
        return valor;
    }

    /// <summary>GET autenticado. Null en 404; el resto de fallos se traducen a errores uniformes sin exponer el token.</summary>
    private async Task<JsonElement?> ObtenerAsync(string ruta, CancellationToken cancelacion, HttpMethod? metodo = null, HttpContent? cuerpo = null, bool deTienda = false,
        Func<string, bool>? sinResultado = null, Func<string, Exception>? alRechazar = null, bool silenciar404 = false, bool noRepetible = false)
    {
        if (string.IsNullOrWhiteSpace(_opciones.Token))
        {
            throw new ExcepcionCasoDeUso(ErrorUniforme.ProveedorFallo(contexto.IdCorrelacion));
        }

        using var solicitud = new HttpRequestMessage(metodo ?? HttpMethod.Get, new Uri(new Uri(_opciones.UrlBase), ruta)) { Content = cuerpo };
        solicitud.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _opciones.Token);
        if (noRepetible) solicitud.Options.Set(ManejadorReintentos.NoRepetible, true);
        if (deTienda && !string.IsNullOrWhiteSpace(_opciones.IdTienda)) solicitud.Headers.Add("X-PF-Store-Id", _opciones.IdTienda);
        HttpResponseMessage respuesta;
        try
        {
            respuesta = await http.SendAsync(solicitud, cancelacion);
        }
        catch (TimeoutException)
        {
            throw new ExcepcionCasoDeUso(ErrorUniforme.ProveedorTiempoAgotado(contexto.IdCorrelacion));
        }
        catch (HttpRequestException)
        {
            throw Fallo();
        }

        using (respuesta)
        {
            if (deTienda && (int)respuesta.StatusCode >= 400 && !(silenciar404 && respuesta.StatusCode == HttpStatusCode.NotFound)) await RegistrarRechazoAsync(respuesta, cancelacion);
            // Un 400 que dice «sin resultados» no es un fallo: se devuelve un documento vacío (a diferencia del 404, que es null).
            if (sinResultado is not null && respuesta.StatusCode == HttpStatusCode.BadRequest
                && sinResultado(await respuesta.Content.ReadAsStringAsync(cancelacion)))
            {
                using var vacio = JsonDocument.Parse("{}");
                return vacio.RootElement.Clone();
            }

            if (alRechazar is not null && respuesta.StatusCode == HttpStatusCode.BadRequest)
                throw alRechazar(await respuesta.Content.ReadAsStringAsync(cancelacion));

            if (respuesta.StatusCode == HttpStatusCode.NotFound) return null;
            if (respuesta.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var segundos = ManejadorReintentos.SegundosSugeridos(respuesta, reloj) ?? 60;
                throw new ExcepcionCasoDeUso(ErrorUniforme.ProveedorSaturado(segundos, contexto.IdCorrelacion));
            }

            if (!respuesta.IsSuccessStatusCode) throw Fallo();
            try
            {
                using var documento = await JsonDocument.ParseAsync(await respuesta.Content.ReadAsStreamAsync(cancelacion), cancellationToken: cancelacion);
                return documento.RootElement.Clone();
            }
            catch (JsonException)
            {
                throw Fallo();
            }
        }
    }

    /// <summary>Warning con código y primeros 500 caracteres del cuerpo; nunca cabeceras ni token.</summary>
    private async Task RegistrarRechazoAsync(HttpResponseMessage respuesta, CancellationToken cancelacion)
    {
        var texto = await respuesta.Content.ReadAsStringAsync(cancelacion);
        log?.LogWarning("Printful rechazó la llamada de tienda: HTTP {Codigo}, cuerpo: {Cuerpo}",
            (int)respuesta.StatusCode, TextoRegistro.Limpiar(texto, 500));
    }

    private ExcepcionCasoDeUso Fallo() => new(ErrorUniforme.ProveedorFallo(contexto.IdCorrelacion));

    private static JsonElement Contenido(JsonElement raiz) => raiz.TryGetProperty("data", out var d) ? d : raiz;

    private static IEnumerable<JsonElement> Datos(JsonElement raiz) =>
        raiz.ValueKind == JsonValueKind.Undefined ? [] :
        raiz.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d.EnumerateArray().ToList() : [];

    private static string Texto(JsonElement e, string nombre) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()! : "";

    private ProductoPrintfulDto Producto(JsonElement e)
    {
        try
        {
            var tecnicas = e.TryGetProperty("techniques", out var t) && t.ValueKind == JsonValueKind.Array
                ? t.EnumerateArray().Select(x => Texto(x, "key")).Where(x => x.Length > 0).ToList()
                : [];
            return new ProductoPrintfulDto(e.GetProperty("id").GetInt32(), Texto(e, "name"), Texto(e, "type"), tecnicas);
        }
        catch (Exception excepcion) when (excepcion is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw Fallo();
        }
    }
}
