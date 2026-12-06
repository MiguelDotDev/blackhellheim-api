using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Pagos;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Aplicacion.Webhooks;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BlackHellHeim.Pruebas.Pagos;

/// <summary>T008 y T013 por HTTP: sesión en el pago, firma en el webhook y ProblemDetails.</summary>
public class PagosEndpointsPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private static readonly string Secreto = "whsec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private static readonly Guid Usuaria = Guid.NewGuid();
    private const string Evento = """{"id":"evt_1","type":"checkout.session.completed","data":{"object":{"id":"cs_x"}}}""";

    private sealed record Sitio(Func<Guid?, HttpClient> Cliente, RepositorioPedidosEnMemoria Pedidos, PasarelaPagoFalsa Pasarela,
        RepositorioEventosEnMemoria Eventos, ConsumidorFalso Consumidor, Guid PedidoId);

    private Sitio Preparar(bool conClave = true, bool conSecreto = true, IPasarelaPago? adaptador = null, ILoggerProvider? registros = null)
    {
        var catalogo = new RepositorioCarritosEnMemoria();
        var d = catalogo.AgregarDiseno("calavera");
        var v = catalogo.AgregarVariante();
        catalogo.Relacionar(d, v);
        var pedidos = new RepositorioPedidosEnMemoria();
        var pedido = Pedido.Crear(Usuaria, "k", new string('a', 64), [new(d.Id, v.Id, 2, 200m)],
            new EnvioPedido("STANDARD", "Envío estándar", 5, 8, 179m), new DomicilioPedido("Ana", "55", "Calle", "CDMX", "CDMX", "06600"), DateTimeOffset.UtcNow);
        pedidos.Pedidos.Add(pedido);
        var pasarela = new PasarelaPagoFalsa(TimeProvider.System);
        var eventos = new RepositorioEventosEnMemoria();
        var consumidor = new ConsumidorFalso("stripe", "checkout.session.completed");
        var f = fabrica.WithWebHostBuilder(b =>
        {
            if (conClave)
            {
                b.UseSetting("Stripe:ClaveSecreta", "clave-de-relleno");
                b.UseSetting("Stripe:UrlExito", "https://web.test/exito");
                b.UseSetting("Stripe:UrlCancelacion", "https://web.test/cancelado");
            }

            if (conSecreto) b.UseSetting("Stripe:SecretoWebhook", Secreto);
            b.ConfigureServices(s =>
            {
                if (registros is not null) s.AddSingleton(registros);
                s.AddSingleton<IRepositorioCarritos>(catalogo);
                s.AddSingleton<IRepositorioPedidos>(pedidos);
                s.AddSingleton<IRepositorioPagos>(new RepositorioPagosEnMemoria());
                s.AddSingleton<IPasarelaPago>(adaptador ?? pasarela);
                s.AddSingleton<ICalculadoraPrecios>(new CalculadoraPreciosFalsa());
                s.AddSingleton<IProveedorImpresion>(new ProveedorEnviosFalso());
                s.AddSingleton<ICacheCotizacionesEnvio>(new CacheCotizacionesFalsa());
                s.AddSingleton<IRepositorioEventos>(eventos);
                // Solo el doble: el consumidor real se prueba aparte.
                foreach (var x in s.Where(x => x.ServiceType == typeof(IManejadorEventoProveedor)).ToList()) s.Remove(x);
                s.AddSingleton<IManejadorEventoProveedor>(consumidor);
            });
        });
        return new Sitio(usuaria =>
        {
            var c = f.CreateClient();
            if (usuaria is { } id)
            {
                using var ambito = f.Services.CreateScope();
                var token = ambito.ServiceProvider.GetRequiredService<IEmisorTokens>().CrearTokenAcceso(new UsuarioIdentidad(id, "c@blackhellheim.test", "Cliente"));
                c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return c;
        }, pedidos, pasarela, eventos, consumidor, pedido.Id);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static Task<HttpResponseMessage> Pagar(Sitio s, Guid? usuaria, Guid? pedido = null) => s.Cliente(usuaria).PostAsync($"/pedidos/{pedido ?? s.PedidoId}/pago", null);

    private static Task<HttpResponseMessage> Webhook(Sitio s, string cuerpo, string? cabecera = "auto")
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var m = new HttpRequestMessage(HttpMethod.Post, "/webhooks/stripe") { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
        if (cabecera == "auto") cabecera = $"t={t},v1={StripeAdaptadorPruebas.Firmar(Secreto, cuerpo, t)}";
        if (cabecera is not null) m.Headers.Add("Stripe-Signature", cabecera);
        return s.Cliente(null).SendAsync(m);
    }

    private sealed class CapturaRegistros : ILoggerProvider, ILogger
    {
        public List<string> Mensajes { get; } = [];
        public ILogger CreateLogger(string categoria) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState estado) where TState : notnull => null;
        public bool IsEnabled(LogLevel nivel) => true;

        public void Log<TState>(LogLevel nivel, EventId evento, TState estado, Exception? excepcion, Func<TState, Exception?, string> formateador)
        {
            lock (Mensajes) Mensajes.Add(formateador(estado, excepcion));
        }
    }

    [Fact]
    public async Task ElWebhookRegistraTipoIdYResultadoSinCuerpoNiFirmaNiSecreto()
    {
        var capturas = new CapturaRegistros();
        var s = Preparar(registros: capturas);
        const string conDatosPersonales = """{"id":"evt_9","type":"checkout.session.completed","data":{"object":{"id":"cs_x","customer_email":"ana.perez@correo.mx","customer_details":{"name":"Ana Pérez"}}}}""";
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var firma = StripeAdaptadorPruebas.Firmar(Secreto, conDatosPersonales, t);

        Assert.Equal(HttpStatusCode.OK, (await Webhook(s, conDatosPersonales, $"t={t},v1={firma}")).StatusCode);

        var linea = Assert.Single(capturas.Mensajes, m => m.Contains("evt_9", StringComparison.Ordinal));
        Assert.Contains("checkout.session.completed", linea);
        Assert.Contains("Procesado", linea);
        var todo = string.Join('\n', capturas.Mensajes);
        foreach (var prohibido in new[] { "ana.perez", "Ana Pérez", "customer_email", firma, Secreto })
            Assert.DoesNotContain(prohibido, todo);
    }

    [Fact]
    public async Task ElWebhookRechazadoPorFirmaSeRegistraSinElCuerpo()
    {
        var capturas = new CapturaRegistros();
        var s = Preparar(registros: capturas);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook(s, Evento, "t=1,v1=abc")).StatusCode);

        Assert.Contains(capturas.Mensajes, m => m.Contains("stripe", StringComparison.OrdinalIgnoreCase) && m.Contains("firma", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(capturas.Mensajes, m => m.Contains("checkout.session", StringComparison.Ordinal) || m.Contains("v1=abc", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PagarExigeSesionYDevuelveUrlYExpiracion()
    {
        var s = Preparar();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Pagar(s, null)).StatusCode);
        Assert.Empty(s.Pasarela.Solicitudes);

        var r = await Pagar(s, Usuaria);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await Json(r);
        Assert.Equal(["expiraUtc", "url"], j.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(HttpStatusCode.NotFound, (await Pagar(s, Guid.NewGuid())).StatusCode);
        s.Pedidos.Pedidos[0].MarcarPagado(DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(s, Usuaria)).StatusCode);
    }

    [Fact]
    public async Task ElClienteNoPuedeInyectarOtroIdEnLasUrlsDeRetorno()
    {
        var m = new StripeAdaptadorPruebas.Manejador(() => new(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"id":"cs","url":"https://c.test","expires_at":4102444800}""")
        });
        var s = Preparar(adaptador: StripeAdaptadorPruebas.Pasarela(m));
        var otro = Guid.NewGuid();

        var r = await s.Cliente(Usuaria).PostAsync($"/pedidos/{s.PedidoId}/pago?pedido={otro}&id={otro}",
            new StringContent($$"""{"pedido":"{{otro}}","pedidoId":"{{otro}}","urlExito":"https://otro.test"}""", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(($"https://web.test/exito?pedido={s.PedidoId}", $"https://web.test/cancelado?pedido={s.PedidoId}"),
            (m.Formulario["success_url"], m.Formulario["cancel_url"]));
    }

    [Theory]
    [InlineData("fallo", 502)]
    [InlineData("tiempo", 504)]
    [InlineData("saturada", 503)]
    public async Task LosFallosDeLaPasarelaSalenComoProblemDetails(string caso, int estado)
    {
        var s = Preparar();
        s.Pasarela.Fallo = new ExcepcionCasoDeUso(caso switch
        {
            "fallo" => ErrorUniforme.PasarelaFallo("c"), "tiempo" => ErrorUniforme.PasarelaTiempoAgotado("c"), _ => ErrorUniforme.PasarelaSaturada("c")
        });

        var r = await Pagar(s, Usuaria);

        Assert.Equal(estado, (int)r.StatusCode);
        var j = await Json(r);
        Assert.StartsWith("pasarela_", j.GetProperty("codigo").GetString());
        Assert.Contains("pago", j.GetProperty("title").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SinClaveElPagoEs503()
    {
        var s = Preparar(conClave: false);
        var r = await Pagar(s, Usuaria);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal("pago_no_configurado", (await Json(r)).GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task ElWebhookFirmadoNoExigeSesionYProcesaUnaVez()
    {
        var s = Preparar();
        Assert.Equal(HttpStatusCode.OK, (await Webhook(s, Evento)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Webhook(s, Evento)).StatusCode);
        Assert.Equal(1, s.Consumidor.Llamadas);
        Assert.Equal(1, s.Eventos.Total);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("basura")]
    [InlineData("t=1,v1=0000000000000000000000000000000000000000000000000000000000000000")]
    public async Task UnaFirmaInvalidaEs401SinRegistrarNada(string? cabecera)
    {
        var s = Preparar();
        var r = await Webhook(s, Evento, cabecera);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, s.Eventos.Total);
    }

    [Theory]
    [InlineData("no es json")]
    [InlineData("[]")]
    [InlineData("""{"type":"x"}""")]
    [InlineData("""{"id":"evt_1"}""")]
    public async Task UnCuerpoFirmadoSinJsonIdOTipoEs400(string cuerpo)
    {
        var s = Preparar();
        Assert.Equal(HttpStatusCode.BadRequest, (await Webhook(s, cuerpo)).StatusCode);
        Assert.Equal(0, s.Eventos.Total);
    }

    [Fact]
    public async Task DemasiadoGrandeEs413SinSecretoEs503YUnConsumidorQueFallaEs500()
    {
        var s = Preparar();
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Webhook(s, "{\"d\":\"" + new string('a', 1024 * 1024) + "\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Webhook(Preparar(conSecreto: false), Evento)).StatusCode);
        s.Consumidor.Fallo = () => new InvalidOperationException("boom");
        Assert.Equal(HttpStatusCode.InternalServerError, (await Webhook(s, Evento)).StatusCode);
        s.Consumidor.Fallo = () => null;
        Assert.Equal(HttpStatusCode.OK, (await Webhook(s, Evento)).StatusCode);
    }
}
