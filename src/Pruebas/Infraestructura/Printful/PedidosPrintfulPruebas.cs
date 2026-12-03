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

/// <summary>HU-30 (T007, T010): pedidos v2 con JSON de ejemplo del OpenAPI oficial (research.md de la 030). Nunca llama a Printful.</summary>
public class PedidosPrintfulPruebas
{
    private sealed class Manejador(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<(HttpMethod Metodo, string Ruta, string? Cuerpo, string? Tienda)> Llamadas { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            Llamadas.Add((r.Method, r.RequestUri!.PathAndQuery, r.Content is null ? null : await r.Content.ReadAsStringAsync(c),
                r.Headers.TryGetValues("X-PF-Store-Id", out var t) ? t.Single() : null));
            return responder(r);
        }
    }

    private static HttpResponseMessage Json(string texto, HttpStatusCode c = HttpStatusCode.OK) =>
        new(c) { Content = new StringContent(texto, Encoding.UTF8, "application/json") };

    private static ProveedorImpresionPrintful Crear(Manejador m) =>
        new(new HttpClient(m), Options.Create(new OpcionesPrintful { Token = "token-de-prueba-no-real", IdTienda = "42" }),
            new MemoryCache(new MemoryCacheOptions()), TimeProvider.System, new ContextoFalso());

    private const string Borrador = """{"data":{"id":123,"external_id":"abc","status":"draft"}}""";

    private static readonly SolicitudPedidoProveedor Solicitud = new("abc", "STANDARD",
        new("Ana", "5512345678", "Calle 1", "Guadalajara", "Jalisco", "44100", "MX"), [new(4012, 2, "https://a.test/a.png", "front", "dtg")]);

    [Fact]
    public async Task CreaElBorradorConPostSinConfirmarYConLaTienda()
    {
        var m = new Manejador(_ => Json(Borrador));

        Assert.Equal(new PedidoProveedor("123", "draft"), await Crear(m).CrearPedidoBorradorAsync(Solicitud, default));

        var (metodo, ruta, cuerpo, tienda) = Assert.Single(m.Llamadas);
        Assert.Equal((HttpMethod.Post, "/v2/orders", "42"), (metodo, ruta, tienda));
        var esperado = """
            {"external_id":"abc","shipping":"STANDARD",
             "recipient":{"name":"Ana","address1":"Calle 1","city":"Guadalajara","state_name":"Jalisco","country_code":"MX","zip":"44100","phone":"5512345678"},
             "order_items":[{"source":"catalog","catalog_variant_id":4012,"quantity":2,
               "placements":[{"placement":"front","technique":"dtg","layers":[{"type":"file","url":"https://a.test/a.png"}]}]}]}
            """;
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(esperado), System.Text.Json.Nodes.JsonNode.Parse(cuerpo!)), cuerpo);
    }

    [Fact]
    public async Task UnRechazo400EsDefinitivoConElMotivoSinFirmas()
    {
        var m = new Manejador(_ => Json("""{"result":"Bad zip https://a.test/a.png?sig=secreta"}""", HttpStatusCode.BadRequest));

        var e = await Assert.ThrowsAsync<PedidoRechazadoException>(() => Crear(m).CrearPedidoBorradorAsync(Solicitud, default));

        Assert.Contains("Bad zip", e.Message);
        Assert.DoesNotContain("secreta", e.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task LosDemasFallosAlCrearSonTemporales(HttpStatusCode codigo) =>
        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => Crear(new Manejador(_ => Json("{}", codigo))).CrearPedidoBorradorAsync(Solicitud, default));

    [Fact]
    public async Task ConsultaPorExternalIdConArrobaYNullSiNoExiste()
    {
        var m = new Manejador(_ => Json(Borrador));
        Assert.Equal(new PedidoProveedor("123", "draft"), await Crear(m).ObtenerPedidoPorExternalIdAsync("abc", default));
        Assert.Equal((HttpMethod.Get, "/v2/orders/@abc", "42"), (m.Llamadas[0].Metodo, m.Llamadas[0].Ruta, m.Llamadas[0].Tienda));

        Assert.Null(await Crear(new Manejador(_ => Json("{}", HttpStatusCode.NotFound))).ObtenerPedidoPorExternalIdAsync("abc", default));
    }

    [Fact]
    public async Task UnaRespuestaSinIdEsFalloTemporal() =>
        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => Crear(new Manejador(_ => Json("""{"data":{}}"""))).CrearPedidoBorradorAsync(Solicitud, default));

    [Fact]
    public async Task ConfirmaConPostAConfirmationYCualquierRechazoEsTemporal()
    {
        var m = new Manejador(_ => Json(Borrador));
        await Crear(m).ConfirmarPedidoAsync("abc", default);
        Assert.Equal((HttpMethod.Post, "/v2/orders/@abc/confirmation", "42"), (m.Llamadas[0].Metodo, m.Llamadas[0].Ruta, m.Llamadas[0].Tienda));

        foreach (var codigo in new[] { HttpStatusCode.BadRequest, HttpStatusCode.NotFound })
            await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => Crear(new Manejador(_ => Json("{}", codigo))).ConfirmarPedidoAsync("abc", default));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, 1)] // pudo haberse creado: no se repite el POST a ciegas
    [InlineData(HttpStatusCode.TooManyRequests, 4)]     // no se procesó: reintento de HU-15
    public async Task ElPostDeCrearSoloSeReintentaSiPrintfulNoLoProceso(HttpStatusCode codigo, int llamadas)
    {
        var m = new Manejador(_ => Json("{}", codigo));
        var cadena = new ManejadorReintentos(TimeSpan.FromSeconds(5), TimeProvider.System, (_, _) => Task.CompletedTask) { InnerHandler = m };
        var adaptador = new ProveedorImpresionPrintful(new HttpClient(cadena), Options.Create(new OpcionesPrintful { Token = "no-real" }),
            new MemoryCache(new MemoryCacheOptions()), TimeProvider.System, new ContextoFalso());

        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => adaptador.CrearPedidoBorradorAsync(Solicitud, default));

        Assert.Equal(llamadas, m.Llamadas.Count);
    }
}
