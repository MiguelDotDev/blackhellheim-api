using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Creadoras;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BlackHellHeim.Pruebas.Creadoras;

/// <summary>HU-31 por HTTP: roles, validación con límite, errores indistinguibles, pedido con y sin código y registros.</summary>
public class CodigosCreadoraEndpointsPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private sealed class Registros : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lineas { get; } = new();
        public ILogger CreateLogger(string categoria) => this;
        public IDisposable? BeginScope<T>(T estado) where T : notnull => null;
        public bool IsEnabled(LogLevel nivel) => true;
        public void Log<T>(LogLevel nivel, EventId id, T estado, Exception? e, Func<T, Exception?, string> formato) => Lineas.Enqueue(formato(estado, e) + e);
        public void Dispose() { }
    }

    private sealed record Sitio(
        RepositorioCodigosEnMemoria Codigos, RepositorioPedidosEnMemoria Pedidos, RepositorioCarritosEnMemoria Catalogo, Registros Registros,
        Func<Guid?, string, HttpClient> Cliente);

    private Sitio Preparar()
    {
        var codigos = new RepositorioCodigosEnMemoria();
        var pedidos = new RepositorioPedidosEnMemoria();
        var catalogo = new RepositorioCarritosEnMemoria();
        var registros = new Registros();
        var f = fabrica.WithWebHostBuilder(b =>
        {
            b.ConfigureLogging(l => l.AddProvider(registros));
            b.ConfigureServices(s =>
            {
                s.AddSingleton<IRepositorioCodigosCreadora>(codigos);
                s.AddSingleton<IRepositorioPedidos>(pedidos);
                s.AddSingleton<IRepositorioCarritos>(catalogo);
                s.AddSingleton<ICalculadoraPrecios>(new CalculadoraPreciosFalsa());
                s.AddSingleton<IProveedorImpresion>(new ProveedorEnviosFalso());
                s.AddSingleton<ICacheCotizacionesEnvio>(new CacheCotizacionesFalsa());
            });
        });
        return new Sitio(codigos, pedidos, catalogo, registros, (usuaria, rol) =>
        {
            var c = f.CreateClient();
            if (usuaria is { } id)
            {
                using var ambito = f.Services.CreateScope();
                var token = ambito.ServiceProvider.GetRequiredService<IEmisorTokens>().CrearTokenAcceso(new UsuarioIdentidad(id, "clienta@blackhellheim.test", rol));
                c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return c;
        });
    }

    private static HttpClient Admin(Sitio s) => s.Cliente(Guid.NewGuid(), "Administrador");

    private static HttpClient Clienta(Sitio s, Guid? id = null) => s.Cliente(id ?? Guid.NewGuid(), "Cliente");

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static Task<HttpResponseMessage> Validar(HttpClient c, string codigo) => c.PostAsJsonAsync("/codigos-creadora/validar", new { codigo });

    [Fact]
    public async Task SinSesionTodoResponde401YLaClientaRecibe403EnAdministracion()
    {
        var s = Preparar();
        var anonima = s.Cliente(null, "");
        var clienta = Clienta(s);
        var alta = new { codigo = "ANA10", nombreCreadora = "Ana" };

        foreach (var r in new[] { await Validar(anonima, "ANA10"), await anonima.GetAsync("/admin/codigos-creadora"), await anonima.PostAsJsonAsync("/admin/codigos-creadora", alta) })
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        foreach (var r in new[] { await clienta.GetAsync("/admin/codigos-creadora"), await clienta.PostAsJsonAsync("/admin/codigos-creadora", alta) })
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Empty(s.Codigos.Codigos);
    }

    [Fact]
    public async Task LaAdministradoraCreaListaYElDuplicadoDa409()
    {
        var s = Preparar();
        var admin = Admin(s);

        var creado = await admin.PostAsJsonAsync("/admin/codigos-creadora", new { codigo = " ana10 ", nombreCreadora = "Ana" });
        var duplicado = await admin.PostAsJsonAsync("/admin/codigos-creadora", new { codigo = "ANA10", nombreCreadora = "Otra" });
        var invalido = await admin.PostAsJsonAsync("/admin/codigos-creadora", new { codigo = "a", nombreCreadora = "" });
        var lista = await Json(await admin.GetAsync("/admin/codigos-creadora"));

        Assert.Equal(HttpStatusCode.Created, creado.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicado.StatusCode);
        Assert.Equal("codigo_creadora_duplicado", (await Json(duplicado)).GetProperty("codigo").GetString());
        Assert.True((await Json(duplicado)).GetProperty("errores").TryGetProperty("codigo", out _));
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/admin/codigos-creadora?tamano=51")).StatusCode);
        var elemento = Assert.Single(lista.GetProperty("elementos").EnumerateArray());
        Assert.Equal(("ANA10", "Ana", true), (elemento.GetProperty("codigo").GetString(), elemento.GetProperty("nombreCreadora").GetString(), elemento.GetProperty("activo").GetBoolean()));
    }

    [Fact]
    public async Task ValidarSoloDevuelveElCodigoEInexistenteEInactivoSonIdenticos()
    {
        var s = Preparar();
        s.Codigos.Agregar("ANA10");
        s.Codigos.Agregar("BAJA1");
        s.Codigos.Inactivos.Add("BAJA1");
        var c = Clienta(s);

        var bien = await Validar(c, "ana10");
        var inexistente = await Validar(c, "NADA1");
        var inactivo = await Validar(c, "BAJA1");

        Assert.Equal("""{"codigo":"ANA10"}""", await bien.Content.ReadAsStringAsync());
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (inexistente.StatusCode, inactivo.StatusCode));
        static string SinCorrelacion(JsonElement j) => string.Join('|', j.EnumerateObject().Where(p => p.Name != "idCorrelacion").Select(p => p.ToString()));
        Assert.Equal(SinCorrelacion(await Json(inexistente)), SinCorrelacion(await Json(inactivo)));
    }

    [Fact]
    public async Task LaValidacionAdmiteDiezPorMinutoYUsuariaYLuegoResponde429()
    {
        var s = Preparar();
        var ana = Guid.NewGuid();
        var c = Clienta(s, ana);

        for (var i = 0; i < 10; i++) Assert.Equal(HttpStatusCode.BadRequest, (await Validar(c, "NADA1")).StatusCode);
        var consultas = s.Codigos.Consultas;
        var frenada = await Validar(c, "NADA1");

        Assert.Equal(HttpStatusCode.TooManyRequests, frenada.StatusCode);
        Assert.Equal("application/problem+json", frenada.Content.Headers.ContentType!.MediaType);
        var j = await Json(frenada);
        Assert.Equal(("demasiadas_solicitudes", 60), (j.GetProperty("codigo").GetString(), j.GetProperty("retryAfter").GetInt32()));
        Assert.Equal(consultas, s.Codigos.Consultas);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Validar(Clienta(s, ana), "NADA1")).StatusCode); // otro token, misma usuaria
        Assert.Equal(HttpStatusCode.BadRequest, (await Validar(Clienta(s), "NADA1")).StatusCode);
    }

    private static object Pedido(Sitio s, Guid variante, string? codigo) => new
    {
        domicilio = new { destinatario = "Ana", telefono = "5512345678", calle = "Calle 1", ciudad = "CDMX", estado = "CDMX", codigoPostal = "06600" },
        lineas = new[] { new { disenoSlug = "calavera", varianteId = variante, cantidad = 1 } },
        metodoEnvioId = "STANDARD",
        codigoCreadora = codigo
    };

    private static Task<HttpResponseMessage> Crear(HttpClient c, object cuerpo, string clave)
    {
        var m = new HttpRequestMessage(HttpMethod.Post, "/pedidos") { Content = JsonContent.Create(cuerpo) };
        m.Headers.Add("Idempotency-Key", clave);
        return c.SendAsync(m);
    }

    private static Guid Sembrar(Sitio s)
    {
        var d = s.Catalogo.AgregarDiseno("calavera");
        var v = s.Catalogo.AgregarVariante();
        s.Catalogo.Relacionar(d, v);
        return v.Id;
    }

    [Fact]
    public async Task ElPedidoGuardaYMuestraElCodigoSoloASuDuena()
    {
        var s = Preparar();
        var v = Sembrar(s);
        s.Codigos.Agregar("ANA10");
        var ana = Clienta(s);

        var creado = await Crear(ana, Pedido(s, v, "ana10"), "k1");
        var id = (await Json(creado)).GetProperty("id").GetGuid();
        var detalle = await ana.GetStringAsync($"/pedidos/{id}");

        Assert.Equal(HttpStatusCode.Created, creado.StatusCode);
        Assert.Contains("\"codigoCreadora\":\"ANA10\"", detalle);
        Assert.DoesNotContain("Creadora Secreta", detalle);
        Assert.Equal(HttpStatusCode.NotFound, (await Clienta(s).GetAsync($"/pedidos/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Crear(ana, Pedido(s, v, null), "k1")).StatusCode);
    }

    [Fact]
    public async Task SinCodigoElPedidoSeComportaIgualCon201200Y409()
    {
        var s = Preparar();
        var v = Sembrar(s);
        var ana = Clienta(s);
        // El cuerpo exacto de antes de HU-31: sin la propiedad.
        var antes = new
        {
            domicilio = new { destinatario = "Ana", telefono = "5512345678", calle = "Calle 1", ciudad = "CDMX", estado = "CDMX", codigoPostal = "06600" },
            lineas = new[] { new { disenoSlug = "calavera", varianteId = v, cantidad = 1 } },
            metodoEnvioId = "STANDARD"
        };

        var primero = await Crear(ana, antes, "k1");
        var repetidos = new[] { await Crear(ana, antes, "k1"), await Crear(ana, Pedido(s, v, null), "k1"), await Crear(ana, Pedido(s, v, ""), "k1"), await Crear(ana, Pedido(s, v, "  "), "k1") };
        var otro = await Crear(ana, new { antes.domicilio, antes.lineas, metodoEnvioId = "STANDARD_CARBON_OFFSET" }, "k1");

        Assert.Equal(HttpStatusCode.Created, primero.StatusCode);
        Assert.All(repetidos, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(HttpStatusCode.Conflict, otro.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Json(primero)).GetProperty("codigoCreadora").ValueKind);
        Assert.Single(s.Pedidos.Pedidos);
        Assert.Equal(0, s.Codigos.Consultas);
    }

    [Fact]
    public async Task ElCodigoNoApareceEnLosRegistros()
    {
        var s = Preparar();
        var v = Sembrar(s);
        s.Codigos.Agregar("ZZRASTRO1");
        var ana = Clienta(s);

        await Validar(ana, "zzrastro1");
        await Validar(ana, "ZZRASTRO2");
        await Crear(ana, Pedido(s, v, "ZZRASTRO1"), "k1");
        await Crear(ana, Pedido(s, v, "ZZRASTRO2"), "k2");

        Assert.NotEmpty(s.Registros.Lineas);
        Assert.DoesNotContain(s.Registros.Lineas, l => l.Contains("ZZRASTRO", StringComparison.OrdinalIgnoreCase));
    }
}
