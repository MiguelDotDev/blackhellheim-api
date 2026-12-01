using System.Net;
using System.Text;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Infraestructura.Printful;
using BlackHellHeim.Pruebas.Aplicacion.Autenticacion;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace BlackHellHeim.Pruebas.Infraestructura.Printful;

/// <summary>
/// HU-26 (T007): el adaptador de tarifas de envío con JSON de ejemplo de la documentación de Printful v2
/// (POST /v2/shipping-rates, leída el 2026-12-01; ver specs/026-cotizar-envio/research.md). Nunca llama a Printful.
/// </summary>
public class EnviosPrintfulPruebas
{
    private const string Token = "token-de-prueba-no-real";

    private sealed class Manejador(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<(HttpMethod Metodo, Uri Url, string? Cuerpo, string? Tienda)> Llamadas { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            Llamadas.Add((r.Method, r.RequestUri!, r.Content is null ? null : await r.Content.ReadAsStringAsync(c),
                r.Headers.TryGetValues("X-PF-Store-Id", out var t) ? t.Single() : null));
            return responder(r);
        }
    }

    private static HttpResponseMessage Json(string texto, HttpStatusCode c = HttpStatusCode.OK) =>
        new(c) { Content = new StringContent(texto, Encoding.UTF8, "application/json") };

    private static ProveedorImpresionPrintful Crear(Manejador m, string token = Token, string idTienda = "") =>
        new(new HttpClient(m), Options.Create(new OpcionesPrintful { Token = token, IdTienda = idTienda }),
            new MemoryCache(new MemoryCacheOptions()), TimeProvider.System, new ContextoFalso());

    private static readonly SolicitudCotizacion Solicitud = new("MX", "Ciudad de México", "06600", [new(4012, 2), new(4013, 1)]);

    private const string Respuesta = """
        {"data":[
          {"shipping":"STANDARD","shipping_method_name":"Flat Rate (Estimated delivery: May 19–24) ","rate":"8.95","currency":"USD",
           "min_delivery_days":3,"max_delivery_days":7,"min_delivery_date":"2026-05-19","max_delivery_date":"2026-05-24",
           "shipments":[{"departure_country":"MX","shipment_items":[{"catalog_variant_id":4012,"quantity":2}],"customs_fees_possible":false}]},
          {"shipping":"EXPRESS","shipping_method_name":"Express","rate":"21.50","currency":"USD","min_delivery_days":1,"max_delivery_days":2}
        ],"extra":[]}
        """;

    private static async Task<ExcepcionCasoDeUso> Falla(Task<IReadOnlyList<TarifaProveedor>> tarea) =>
        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(async () => await tarea);

    [Fact]
    public async Task CotizaConPostALaRutaDeTarifasConDestinatarioMxYLineasDeCatalogo()
    {
        var m = new Manejador(_ => Json(Respuesta));

        await Crear(m).CotizarEnvioAsync(Solicitud, default);

        var (metodo, url, cuerpo, _) = Assert.Single(m.Llamadas);
        Assert.Equal(HttpMethod.Post, metodo);
        Assert.Equal("/v2/shipping-rates", url.AbsolutePath);
        using var doc = JsonDocument.Parse(cuerpo!);
        var raiz = doc.RootElement;
        var destinatario = raiz.GetProperty("recipient");
        Assert.Equal("MX", destinatario.GetProperty("country_code").GetString());
        Assert.Equal("06600", destinatario.GetProperty("zip").GetString()); // cadena: Printful rechaza un zip numérico
        Assert.Equal("Ciudad de México", destinatario.GetProperty("city").GetString());
        Assert.Equal("USD", raiz.GetProperty("currency").GetString());
        var lineas = raiz.GetProperty("order_items").EnumerateArray().ToList();
        Assert.Equal(2, lineas.Count);
        Assert.All(lineas, l => Assert.Equal("catalog", l.GetProperty("source").GetString()));
        Assert.Equal([(4012, 2), (4013, 1)], lineas.Select(l => (l.GetProperty("catalog_variant_id").GetInt32(), l.GetProperty("quantity").GetInt32())));
    }

    [Fact]
    public async Task DevuelveLasTarifasConImporteDecimalMonedaYDias()
    {
        var m = new Manejador(_ => Json(Respuesta));

        var r = await Crear(m).CotizarEnvioAsync(Solicitud, default);

        Assert.Equal(
            [new TarifaProveedor("STANDARD", "Flat Rate (Estimated delivery: May 19–24)", 8.95m, "USD", 3, 7),
             new TarifaProveedor("EXPRESS", "Express", 21.50m, "USD", 1, 2)], r);
    }

    [Fact]
    public async Task ConTokenDeCuentaEnviaElIdDeTiendaYSinElNoLoEnvia()
    {
        var con = new Manejador(_ => Json(Respuesta));
        var sin = new Manejador(_ => Json(Respuesta));

        await Crear(con, idTienda: "1234567").CotizarEnvioAsync(Solicitud, default);
        await Crear(sin).CotizarEnvioAsync(Solicitud, default);

        Assert.Equal("1234567", con.Llamadas.Single().Tienda);
        Assert.Null(sin.Llamadas.Single().Tienda);
    }

    [Fact]
    public async Task UnaTarifaSinEstimacionDeDiasOSinImporteValidoSeOmiteEnLugarDeInventarla()
    {
        var m = new Manejador(_ => Json("""
            {"data":[
              {"shipping":"A","shipping_method_name":"Sin días","rate":"5.00","currency":"USD"},
              {"shipping":"B","shipping_method_name":"Importe malo","rate":"abc","currency":"USD","min_delivery_days":1,"max_delivery_days":2},
              {"shipping":"C","shipping_method_name":"Negativo","rate":"-1.00","currency":"USD","min_delivery_days":1,"max_delivery_days":2},
              {"shipping":"D","shipping_method_name":"Buena","rate":"6.00","currency":"USD","min_delivery_days":2,"max_delivery_days":4}
            ]}
            """));

        var r = await Crear(m).CotizarEnvioAsync(Solicitud, default);

        Assert.Equal("D", Assert.Single(r).Id);
    }

    [Fact]
    public async Task UnaMonedaDistintaDeUsdEsFalloDelProveedor()
    {
        var m = new Manejador(_ => Json("""{"data":[{"shipping":"S","shipping_method_name":"x","rate":"100.00","currency":"MXN","min_delivery_days":1,"max_delivery_days":2}]}"""));

        var e = await Falla(Crear(m).CotizarEnvioAsync(Solicitud, default));

        Assert.Equal(TipoError.ProveedorFallo, e.Error.Tipo);
    }

    [Theory]
    [InlineData("""{"data":[],"extra":[]}""")]
    [InlineData("""{"extra":[]}""")]
    public async Task SinTarifasEnLaRespuestaDevuelveListaVacia(string cuerpo)
    {
        var r = await Crear(new Manejador(_ => Json(cuerpo))).CotizarEnvioAsync(Solicitud, default);

        Assert.Empty(r);
    }

    [Fact]
    public async Task ElRechazoNoSePudoCalcularDePrintfulEsListaVaciaNoUnFallo()
    {
        var m = new Manejador(_ => Json("""{"code":400,"result":"No rates could be calculated for the request","error":{"reason":"BadRequest","message":"No rates could be calculated for the request"}}""",
            HttpStatusCode.BadRequest));

        var r = await Crear(m).CotizarEnvioAsync(Solicitud, default);

        Assert.Empty(r);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"reason":"BadRequest","message":"Invalid country code"}}""")]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":{"reason":"Unauthorized"}}""")]
    [InlineData(HttpStatusCode.NotFound, """{"error":{"message":"Store not found or not accessible by this user!"}}""")]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.BadGateway, "no es json")]
    public async Task LosDemasErroresDelProveedorSonFalloSinExponerSuCuerpo(HttpStatusCode codigo, string cuerpo)
    {
        var e = await Falla(Crear(new Manejador(_ => Json(cuerpo, codigo))).CotizarEnvioAsync(Solicitud, default));

        Assert.Equal(TipoError.ProveedorFallo, e.Error.Tipo);
        Assert.DoesNotContain("Store not found", e.Error.Mensaje);
        Assert.DoesNotContain(Token, e.Error.Mensaje);
    }

    [Fact]
    public async Task UnaRespuestaQueNoEsJsonEsFalloDelProveedor()
    {
        var e = await Falla(Crear(new Manejador(_ => Json("<html>"))).CotizarEnvioAsync(Solicitud, default));

        Assert.Equal(TipoError.ProveedorFallo, e.Error.Tipo);
    }

    [Fact]
    public async Task Un429EsSaturacionConLosSegundosQueSugiereElProveedor()
    {
        var m = new Manejador(_ =>
        {
            var r = Json("{}", HttpStatusCode.TooManyRequests);
            r.Headers.RetryAfter = new(TimeSpan.FromSeconds(45));
            return r;
        });

        var e = await Falla(Crear(m).CotizarEnvioAsync(Solicitud, default));

        Assert.Equal(TipoError.ProveedorSaturado, e.Error.Tipo);
        Assert.Equal(45, e.Error.ReintentarEnSegundos);
    }

    [Fact]
    public async Task UnaRedCaidaEsFalloYUnTiempoAgotadoEsTiempoAgotado()
    {
        var caida = new Manejador(_ => throw new HttpRequestException("sin red"));
        var lenta = new Manejador(_ => throw new TimeoutException());

        Assert.Equal(TipoError.ProveedorFallo, (await Falla(Crear(caida).CotizarEnvioAsync(Solicitud, default))).Error.Tipo);
        Assert.Equal(TipoError.ProveedorTiempoAgotado, (await Falla(Crear(lenta).CotizarEnvioAsync(Solicitud, default))).Error.Tipo);
    }

    [Fact]
    public async Task SinTokenNoSeLlamaAPrintful()
    {
        var m = new Manejador(_ => Json(Respuesta));

        var e = await Falla(Crear(m, token: "").CotizarEnvioAsync(Solicitud, default));

        Assert.Equal(TipoError.ProveedorFallo, e.Error.Tipo);
        Assert.Empty(m.Llamadas);
    }
}
