using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Pagos;
using BlackHellHeim.Infraestructura.Pagos;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace BlackHellHeim.Pruebas.Pagos;

/// <summary>T007, T010 y T012: opciones, adaptador (HTTP simulado) y firma. Stripe nunca se llama.</summary>
public class StripeAdaptadorPruebas
{
    private static readonly string Secreto = "whsec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private const string Cuerpo = """{"id":"evt_1","type":"checkout.session.completed"}""";

    public static string Firmar(string secreto, string cuerpo, long t) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), Encoding.UTF8.GetBytes($"{t}.{cuerpo}")));

    private static bool Valida(string? cabecera, string cuerpo = Cuerpo) =>
        VerificadorFirmaStripe.EsValida(Secreto, Encoding.UTF8.GetBytes(cuerpo), cabecera, Ahora);

    private static string Cabecera(int desfase = 0)
    {
        var t = Ahora.ToUnixTimeSeconds() + desfase;
        return $"t={t},v1={Firmar(Secreto, Cuerpo, t)}";
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-300)]
    [InlineData(300)]
    public void LaFirmaValidaDentroDeLaToleranciaSeAcepta(int desfase) => Assert.True(Valida(Cabecera(desfase)));

    [Theory]
    [InlineData(-301)]
    [InlineData(301)]
    public void UnaMarcaViejaOFuturaSeRechaza(int desfase) => Assert.False(Valida(Cabecera(desfase)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("basura")]
    [InlineData("t=abc,v1=00")]
    [InlineData("v1=0000")]
    [InlineData("t=99999999999999999999,v1=00")]
    [InlineData("t=9223372036854775807,v1=00")]
    public void UnaCabeceraAusenteOMalFormadaSeRechaza(string? cabecera) => Assert.False(Valida(cabecera));

    [Fact]
    public void UnCuerpoAlteradoOReformateadoSeRechaza()
    {
        Assert.False(Valida(Cabecera(), Cuerpo.Replace("evt_1", "evt_2")));
        Assert.False(Valida(Cabecera(), Cuerpo.Replace(",", ", ")));
    }

    [Fact]
    public void BastaUnV1ValidoYSeIgnoranOtrosEsquemas()
    {
        var t = Ahora.ToUnixTimeSeconds();
        var buena = Firmar(Secreto, Cuerpo, t);
        var mala = new string('0', 64);
        Assert.True(Valida($"t={t},v1={mala},v1=zz,v1={buena},otro=x"));
        Assert.False(Valida($"t={t},v0={buena}"));
        Assert.False(Valida($"t={t},v1={Firmar("whsec_otro", Cuerpo, t)}"));
        Assert.False(VerificadorFirmaStripe.EsValida("", Encoding.UTF8.GetBytes(Cuerpo), $"t={t},v1={Firmar("", Cuerpo, t)}", Ahora));
    }

    // --- Opciones ---
    private static OpcionesStripe Opciones() => new() { ClaveSecreta = "clave-de-relleno", UrlExito = "https://web.test/exito", UrlCancelacion = "https://web.test/cancelado" };

    [Fact]
    public void LosValoresPorOmisionSonValidosYSinClaveElPagoNoEstaDisponible()
    {
        var o = new OpcionesStripe();
        o.Validar();
        Assert.Equal(["card", "oxxo"], o.Metodos());
        Assert.Equal((3, 23), (o.DiasVigenciaOxxo, o.HorasExpiracion));
        Assert.False(o.PagoDisponible);
        Assert.True(Opciones().PagoDisponible);
        var sinUrl = Opciones();
        sinUrl.UrlExito = "";
        Assert.False(sinUrl.PagoDisponible);
    }

    [Fact]
    public void LosMetodosSeLeenDeUnaSolaVariableSeparadaPorComas()
    {
        var o = Opciones();
        o.MetodosPago = " Card , oxxo,card";
        o.Validar();
        Assert.Equal(["card", "oxxo"], o.Metodos());
    }

    [Theory]
    [InlineData("", 3, 23, "https://web.test/a")]
    [InlineData("card,spei", 3, 23, "https://web.test/a")]
    [InlineData("card", 0, 23, "https://web.test/a")]
    [InlineData("card", 8, 23, "https://web.test/a")]
    [InlineData("card", 3, 0, "https://web.test/a")]
    [InlineData("card", 3, 24, "https://web.test/a")]
    [InlineData("card", 3, 23, "no-es-url")]
    public void LasOpcionesFueraDeRangoImpidenArrancar(string metodos, int dias, int horas, string url)
    {
        var o = Opciones();
        (o.MetodosPago, o.DiasVigenciaOxxo, o.HorasExpiracion, o.UrlExito) = (metodos, dias, horas, url);
        Assert.Throws<InvalidOperationException>(o.Validar);
    }

    // --- Adaptador ---
    internal sealed class Manejador(Func<HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? Peticion { get; private set; }
        public Dictionary<string, string> Formulario { get; private set; } = [];
        public string Cuerpo { get; private set; } = "";
        public string? Tipo { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            Peticion = r;
            (Cuerpo, Tipo) = (await r.Content!.ReadAsStringAsync(c), r.Content.Headers.ContentType?.MediaType);
            Formulario = Cuerpo.Split('&').Select(p => p.Split('='))
                .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]));
            return responder();
        }
    }

    internal static PasarelaPagoStripe Pasarela(Manejador m, OpcionesStripe? o = null, ILogger<PasarelaPagoStripe>? registro = null) => new(new HttpClient(m), Microsoft.Extensions.Options.Options.Create(o ?? Opciones()),
        new RelojFalso(Ahora), new ContextoEjecucionFalso { IdCorrelacion = "c" }, registro ?? NullLogger<PasarelaPagoStripe>.Instance);

    private sealed class Registro : ILogger<PasarelaPagoStripe>
    {
        public List<string> Lineas { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel nivel) => true;
        public void Log<TState>(LogLevel nivel, EventId id, TState estado, Exception? e, Func<TState, Exception?, string> formato) => Lineas.Add(formato(estado, e));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task ElErrorDeStripeSeRegistraRecortadoYSinClaves(HttpStatusCode estado)
    {
        var mensaje = "Clave sk_test_****abcd no válida\\nfalsa " + new string('x', 1000);
        var cuerpo = $$$"""{"error":{"type":"invalid_request_error","code":"parameter_unknown","param":"payment_method_types","message":"{{{mensaje}}}","extra":"no-registrar"}}""";
        var registro = new Registro();

        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => Pasarela(new Manejador(() => Json(estado, cuerpo)), registro: registro).CrearSesionAsync(new(Guid.NewGuid(), 500, ["card"]), default));

        var linea = Assert.Single(registro.Lineas);
        Assert.Contains("tipo invalid_request_error, código parameter_unknown, parámetro payment_method_types: Clave [oculto] no válida falsa", linea);
        Assert.DoesNotContain("sk_test", linea);
        Assert.DoesNotContain("no-registrar", linea);
        Assert.DoesNotContain("clave-de-relleno", linea);
        Assert.DoesNotContain('\n', linea);
        Assert.True(linea.Length < 500);
    }

    [Theory]
    [InlineData("sk_test_51AbC****wxyz")]
    [InlineData("whsec_AbC123")]
    [InlineData("rk_test_AbC123")]
    public async Task UnaClaveEnElMensajeDeStripeQuedaOculta(string clave)
    {
        var registro = new Registro();
        var cuerpo = $$$"""{"error":{"message":"Clave {{{clave}}} rechazada"}}""";
        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => Pasarela(new Manejador(() => Json(HttpStatusCode.Unauthorized, cuerpo)), registro: registro).CrearSesionAsync(new(Guid.NewGuid(), 500, ["card"]), default));
        var linea = Assert.Single(registro.Lineas);
        Assert.Contains("Clave [oculto] rechazada", linea);
        Assert.DoesNotContain("AbC", linea);
    }

    [Fact]
    public void SiLaBusquedaDeClavesVenceSeOcultaTodoElTexto()
    {
        var lento = new Regex("(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(1));
        Assert.Equal("[oculto]", PasarelaPagoStripe.OcultarClaves("sk_test_secreta " + new string('a', 40) + "!", lento));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("""{"error":"texto"}""")]
    public async Task UnErrorIlegibleRegistraElEstadoHttp(string cuerpo)
    {
        var registro = new Registro();
        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => Pasarela(new Manejador(() => Json(HttpStatusCode.BadRequest, cuerpo)), registro: registro).CrearSesionAsync(new(Guid.NewGuid(), 500, ["card"]), default));
        Assert.Contains("HTTP 400", Assert.Single(registro.Lineas));
    }

    private static HttpResponseMessage Json(HttpStatusCode estado, string json) => new(estado) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task EnviaElFormularioDeCheckoutYLeeLaSesion()
    {
        var pedido = Guid.NewGuid();
        var expira = Ahora.AddHours(23).ToUnixTimeSeconds();
        var m = new Manejador(() => Json(HttpStatusCode.OK, $$"""{"id":"cs_test_a","url":"https://checkout.stripe.test/a","expires_at":{{expira}}}"""));

        var s = await Pasarela(m).CrearSesionAsync(new(pedido, 57900, ["card", "oxxo"]), default);

        Assert.Equal(new SesionPago("cs_test_a", "https://checkout.stripe.test/a", Ahora.AddHours(23)), s);
        Assert.Equal("https://api.stripe.com/v1/checkout/sessions", m.Peticion!.RequestUri!.ToString());
        Assert.Equal("Bearer clave-de-relleno", m.Peticion.Headers.Authorization!.ToString());
        var f = m.Formulario;
        Assert.Equal(("payment", "mxn", "57900", "1"), (f["mode"], f["line_items[0][price_data][currency]"], f["line_items[0][price_data][unit_amount]"], f["line_items[0][quantity]"]));
        Assert.Equal(("card", "oxxo", "3"), (f["allowed_payment_method_types[0]"], f["allowed_payment_method_types[1]"], f["payment_method_options[oxxo][expires_after_days]"]));
        Assert.DoesNotContain(f.Keys, k => k.StartsWith("payment_method_types", StringComparison.Ordinal));
        Assert.Equal((pedido.ToString(), pedido.ToString(), expira.ToString()), (f["client_reference_id"], f["metadata[pedido_id]"], f["expires_at"]));
        Assert.Equal(($"https://web.test/exito?pedido={pedido}", $"https://web.test/cancelado?pedido={pedido}"), (f["success_url"], f["cancel_url"]));
    }

    [Theory]
    [InlineData(null, "es-419")]
    [InlineData("auto", "auto")]
    public async Task ElCuerpoEnviadoAStripeEsExactamenteElEsperado(string? configurado, string enviado)
    {
        var pedido = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var o = Opciones();
        if (configurado is not null) o.Idioma = configurado;
        var m = new Manejador(() => Json(HttpStatusCode.OK, """{"id":"cs","url":"https://c.test","expires_at":1}"""));

        await Pasarela(m, o).CrearSesionAsync(new(pedido, 57900, ["card", "oxxo"]), default);

        var campos = new[]
        {
            ("mode", "payment"), ("locale", enviado),
            ("line_items[0][quantity]", "1"), ("line_items[0][price_data][currency]", "mxn"),
            ("line_items[0][price_data][unit_amount]", "57900"), ("line_items[0][price_data][product_data][name]", "Pedido BlackHellHeim"),
            ("client_reference_id", pedido.ToString()), ("metadata[pedido_id]", pedido.ToString()),
            ("expires_at", Ahora.AddHours(23).ToUnixTimeSeconds().ToString()),
            ("success_url", $"https://web.test/exito?pedido={pedido}"), ("cancel_url", $"https://web.test/cancelado?pedido={pedido}"),
            ("allowed_payment_method_types[0]", "card"), ("allowed_payment_method_types[1]", "oxxo"),
            ("payment_method_options[oxxo][expires_after_days]", "3")
        };
        Assert.Equal("application/x-www-form-urlencoded", m.Tipo);
        Assert.Equal(await new FormUrlEncodedContent(campos.Select(c => KeyValuePair.Create(c.Item1, c.Item2))).ReadAsStringAsync(), m.Cuerpo);
    }

    [Theory]
    [InlineData("es-MX")]
    [InlineData("ES-419")]
    [InlineData("")]
    public void UnIdiomaQueStripeNoAdmiteImpideArrancar(string idioma)
    {
        var o = Opciones();
        o.Idioma = idioma;

        Assert.Contains("Stripe__Idioma", Assert.Throws<InvalidOperationException>(o.Validar).Message);
    }

    [Theory]
    [InlineData("https://web.test/exito", "https://web.test/exito?pedido={0}")]
    [InlineData("https://web.test:8443/exito?origen=stripe&q=a%20b%26c#fin", "https://web.test:8443/exito?origen=stripe&q=a%20b%26c&pedido={0}#fin")]
    [InlineData("https://web.test/exito?pedido=otro&x=1&PEDIDO=mas", "https://web.test/exito?x=1&pedido={0}")]
    public async Task LasUrlsDeRetornoLlevanElIdDelPedido(string urlBase, string esperada)
    {
        var pedido = Guid.NewGuid();
        var o = Opciones();
        (o.UrlExito, o.UrlCancelacion) = (urlBase, urlBase);
        var m = new Manejador(() => Json(HttpStatusCode.OK, """{"id":"cs","url":"https://c.test","expires_at":1}"""));

        await Pasarela(m, o).CrearSesionAsync(new(pedido, 500, ["card"]), default);

        var url = string.Format(esperada, pedido);
        Assert.Equal((url, url), (m.Formulario["success_url"], m.Formulario["cancel_url"]));
    }

    [Fact]
    public async Task SinOxxoNoEnviaSuVigencia()
    {
        var m = new Manejador(() => Json(HttpStatusCode.OK, """{"id":"cs","url":"https://c.test","expires_at":1}"""));
        await Pasarela(m).CrearSesionAsync(new(Guid.NewGuid(), 500, ["card"]), default);
        Assert.DoesNotContain(m.Formulario.Keys, k => k.Contains("oxxo"));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"code":"x"}}""", TipoError.ProveedorFallo)]
    [InlineData(HttpStatusCode.InternalServerError, "", TipoError.ProveedorFallo)]
    [InlineData(HttpStatusCode.TooManyRequests, "", TipoError.ProveedorSaturado)]
    [InlineData(HttpStatusCode.OK, "no es json", TipoError.ProveedorFallo)]
    [InlineData(HttpStatusCode.OK, """{"id":"cs"}""", TipoError.ProveedorFallo)]
    public async Task LosFallosDeStripeSeTraducen(HttpStatusCode estado, string cuerpo, TipoError tipo)
    {
        var e = await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => Pasarela(new Manejador(() => Json(estado, cuerpo))).CrearSesionAsync(new(Guid.NewGuid(), 500, ["card"]), default));
        Assert.Equal(tipo, e.Error.Tipo);
        Assert.StartsWith("pasarela_", e.Error.Codigo);
    }

    [Fact]
    public async Task SinRespuestaATiempoEsTiempoAgotadoYSinRedEsFallo()
    {
        async Task<TipoError> Con(Exception x) => (await Assert.ThrowsAsync<ExcepcionCasoDeUso>(
            () => Pasarela(new Manejador(() => throw x)).CrearSesionAsync(new(Guid.NewGuid(), 500, ["card"]), default))).Error.Tipo;

        Assert.Equal(TipoError.ProveedorTiempoAgotado, await Con(new TaskCanceledException()));
        Assert.Equal(TipoError.ProveedorFallo, await Con(new HttpRequestException()));
    }
}
