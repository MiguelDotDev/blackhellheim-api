using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>T006 y T008 por HTTP: sesión, clave de idempotencia, DTO, ProblemDetails y aislamiento entre usuarias.</summary>
public class PedidosEndpointsPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private sealed record Sitio(
        RepositorioCarritosEnMemoria Catalogo, RepositorioPedidosEnMemoria Pedidos, CalculadoraPreciosFalsa Precios, ProveedorEnviosFalso Proveedor,
        Func<Guid?, HttpClient> Cliente);

    private Sitio Preparar()
    {
        var catalogo = new RepositorioCarritosEnMemoria();
        var pedidos = new RepositorioPedidosEnMemoria();
        var precios = new CalculadoraPreciosFalsa();
        var proveedor = new ProveedorEnviosFalso();
        var cache = new CacheCotizacionesFalsa();
        var f = fabrica.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<IRepositorioCarritos>(catalogo);
            s.AddSingleton<IRepositorioPedidos>(pedidos);
            s.AddSingleton<ICalculadoraPrecios>(precios);
            s.AddSingleton<IProveedorImpresion>(proveedor);
            s.AddSingleton<ICacheCotizacionesEnvio>(cache);
        }));
        return new Sitio(catalogo, pedidos, precios, proveedor, usuaria =>
        {
            var c = f.CreateClient();
            if (usuaria is { } id)
            {
                using var ambito = f.Services.CreateScope();
                var token = ambito.ServiceProvider.GetRequiredService<IEmisorTokens>().CrearTokenAcceso(new UsuarioIdentidad(id, "clienta@blackhellheim.test", "Cliente"));
                c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return c;
        });
    }

    private static (RepositorioCarritosEnMemoria.DisenoFalso D, RepositorioCarritosEnMemoria.VarianteFalsa V) Sembrar(Sitio s)
    {
        var d = s.Catalogo.AgregarDiseno("calavera");
        var v = s.Catalogo.AgregarVariante();
        s.Catalogo.Relacionar(d, v);
        return (d, v);
    }

    private static object Cuerpo(string slug, Guid variante, int cantidad = 2, string cp = "06600", string metodo = "STANDARD") => new
    {
        domicilio = new { destinatario = "Ana López", telefono = "5512345678", calle = "Calle 1 #2", ciudad = "Ciudad de México", estado = "Ciudad de México", codigoPostal = cp },
        lineas = new[] { new { disenoSlug = slug, varianteId = variante, cantidad } },
        metodoEnvioId = metodo
    };

    private static Task<HttpResponseMessage> Post(HttpClient c, object cuerpo, string? clave)
    {
        var m = new HttpRequestMessage(HttpMethod.Post, "/pedidos") { Content = JsonContent.Create(cuerpo) };
        if (clave is not null) m.Headers.Add("Idempotency-Key", clave);
        return c.SendAsync(m);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task SinSesionResponde401EnAmbasRutas()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        var c = s.Cliente(null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(c, Cuerpo(d.Slug, v.Id), "k1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync($"/pedidos/{Guid.NewGuid()}")).StatusCode);
        Assert.Empty(s.Pedidos.Pedidos);
        Assert.Empty(s.Proveedor.Solicitudes);
    }

    [Fact]
    public async Task CreaConSesionDevuelve201ConLosMontosDelServidorEIgnoraPreciosDelCliente()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);

        var r = await Post(s.Cliente(Guid.NewGuid()), new
        {
            domicilio = new { destinatario = "Ana", telefono = "5512345678", calle = "Calle 1", ciudad = "CDMX", estado = "CDMX", codigoPostal = "06600" },
            lineas = new[] { new { disenoSlug = d.Slug, varianteId = v.Id, cantidad = 2, precioUnitarioMxn = 1 } },
            metodoEnvioId = "STANDARD",
            totalMxn = 1, envioMxn = 0, subtotalMxn = 1
        }, "k1");

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var j = await Json(r);
        Assert.Equal("PendientePago", j.GetProperty("estado").GetString());
        Assert.Equal((400m, 179m, 579m), (j.GetProperty("subtotalMxn").GetDecimal(), j.GetProperty("envioMxn").GetDecimal(), j.GetProperty("totalMxn").GetDecimal()));
        Assert.Equal(200m, j.GetProperty("lineas")[0].GetProperty("precioUnitarioMxn").GetDecimal());
        Assert.Equal("Envío estándar", j.GetProperty("metodoEnvioNombre").GetString());
        Assert.Equal("CDMX", j.GetProperty("domicilio").GetProperty("estado").GetString());
        Assert.False(j.TryGetProperty("claveIdempotencia", out _) || j.TryGetProperty("huellaCuerpo", out _) || j.TryGetProperty("usuarioId", out _));
    }

    [Fact]
    public async Task RepetirConLaMismaClaveDevuelve200ConElMismoPedidoYOtroCuerpoDa409()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        var c = s.Cliente(Guid.NewGuid());
        var primero = await Json(await Post(c, Cuerpo(d.Slug, v.Id), "k1"));

        var repetido = await Post(c, Cuerpo(d.Slug, v.Id), "k1");
        var otro = await Post(c, Cuerpo(d.Slug, v.Id, cantidad: 3), "k1");

        Assert.Equal(HttpStatusCode.OK, repetido.StatusCode);
        Assert.Equal(primero.GetProperty("id").GetGuid(), (await Json(repetido)).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, otro.StatusCode);
        Assert.Equal("application/problem+json", otro.Content.Headers.ContentType!.MediaType);
        Assert.Single(s.Pedidos.Pedidos);
    }

    [Fact]
    public async Task SinCabeceraIdempotencyKeyDa400ConProblemDetails()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);

        var r = await Post(s.Cliente(Guid.NewGuid()), Cuerpo(d.Slug, v.Id), null);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        Assert.Empty(s.Pedidos.Pedidos);
    }

    [Theory]
    [InlineData("cp")]
    [InlineData("sinLineas")]
    [InlineData("sinCuerpo")]
    [InlineData("sinEstado")]
    [InlineData("metodo")]
    [InlineData("diseno")]
    public async Task LosCuerposInvalidosDan400ConErroresPorCampoSinLlamarAPrintful(string caso)
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        object cuerpo = caso switch
        {
            "cp" => Cuerpo(d.Slug, v.Id, cp: "0660"),
            "sinLineas" => new { domicilio = ((dynamic)Cuerpo(d.Slug, v.Id)).domicilio, lineas = Array.Empty<object>(), metodoEnvioId = "STANDARD" },
            "sinCuerpo" => new { },
            "sinEstado" => new { domicilio = new { destinatario = "A", telefono = "1", calle = "C", ciudad = "X", codigoPostal = "06600" }, lineas = ((dynamic)Cuerpo(d.Slug, v.Id)).lineas, metodoEnvioId = "STANDARD" },
            "metodo" => Cuerpo(d.Slug, v.Id, metodo: "EXPRESS"),
            _ => Cuerpo("no-existe", v.Id)
        };

        var r = await Post(s.Cliente(Guid.NewGuid()), cuerpo, "k1");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        Assert.NotEmpty((await Json(r)).GetProperty("errores").EnumerateObject());
        Assert.Empty(s.Pedidos.Pedidos);
        if (caso != "metodo") Assert.Empty(s.Proveedor.Solicitudes);
    }

    [Fact]
    public async Task SinTipoDeCambioDa503()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        s.Precios.HayTipoCambio = false;

        var r = await Post(s.Cliente(Guid.NewGuid()), Cuerpo(d.Slug, v.Id), "k1");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Empty(s.Pedidos.Pedidos);
    }

    [Theory]
    [InlineData(TipoError.ProveedorFallo, 502)]
    [InlineData(TipoError.ProveedorTiempoAgotado, 504)]
    public async Task LasFallasDePrintfulSeTraducenYNoCreanNada(TipoError tipo, int estado)
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        s.Proveedor.Falla = new ExcepcionCasoDeUso(tipo == TipoError.ProveedorFallo ? ErrorUniforme.ProveedorFallo("i") : ErrorUniforme.ProveedorTiempoAgotado("i"));

        var r = await Post(s.Cliente(Guid.NewGuid()), Cuerpo(d.Slug, v.Id), "k1");

        Assert.Equal(estado, (int)r.StatusCode);
        Assert.Empty(s.Pedidos.Pedidos);
    }

    [Fact]
    public async Task SoloLaDuenaLeeSuPedidoYOtraUsuariaRecibe404()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        var ana = s.Cliente(Guid.NewGuid());
        var id = (await Json(await Post(ana, Cuerpo(d.Slug, v.Id), "k1"))).GetProperty("id").GetGuid();

        var propio = await ana.GetAsync($"/pedidos/{id}");
        var ajeno = await s.Cliente(Guid.NewGuid()).GetAsync($"/pedidos/{id}");

        Assert.Equal(HttpStatusCode.OK, propio.StatusCode);
        Assert.Equal(id, (await Json(propio)).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, ajeno.StatusCode);
        Assert.Equal("application/problem+json", ajeno.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/pedidos/{Guid.NewGuid()}")).StatusCode);
    }
}
