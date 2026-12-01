using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Carritos;

/// <summary>T007, T010 y T012 por HTTP: rutas protegidas, DTO, ProblemDetails y precio siempre del servidor (dobles, sin base real).</summary>
public class CarritosEndpointsPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private sealed record Sitio(RepositorioCarritosEnMemoria Repo, CalculadoraPreciosFalsa Precios, Func<bool, HttpClient> Cliente);

    private Sitio Preparar()
    {
        var repo = new RepositorioCarritosEnMemoria();
        var precios = new CalculadoraPreciosFalsa();
        var f = fabrica.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<IRepositorioCarritos>(repo);
            s.AddSingleton<ICalculadoraPrecios>(precios);
        }));
        return new Sitio(repo, precios, conSesion =>
        {
            var c = f.CreateClient();
            if (conSesion)
            {
                using var ambito = f.Services.CreateScope();
                var token = ambito.ServiceProvider.GetRequiredService<IEmisorTokens>()
                    .CrearTokenAcceso(new UsuarioIdentidad(Guid.NewGuid(), "clienta@blackhellheim.test", "Cliente"));
                c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return c;
        });
    }

    private static (RepositorioCarritosEnMemoria.DisenoFalso D, RepositorioCarritosEnMemoria.VarianteFalsa V) Sembrar(Sitio s, string slug = "calavera", decimal costo = 10m)
    {
        var d = s.Repo.AgregarDiseno(slug);
        var v = s.Repo.AgregarVariante(costo: costo);
        s.Repo.Relacionar(d, v);
        return (d, v);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static string Ruta(string slug, Guid variante) => $"/carrito/lineas/{slug}/{variante}";

    // --- Sin sesión: 401 en las cuatro rutas ---
    [Fact]
    public async Task SinSesionLasCuatroRutasDan401()
    {
        var s = Preparar();
        var c = s.Cliente(false);
        var cuerpo = JsonContent.Create(new { cantidad = 1 });

        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/carrito")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PutAsync(Ruta("calavera", Guid.NewGuid()), cuerpo)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.DeleteAsync("/carrito")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/carrito/fusionar", new { lineas = Array.Empty<object>() })).StatusCode);
        Assert.Empty(s.Repo.Carritos);
    }

    [Fact]
    public async Task ConSesionUnCarritoNuevoEsVacio()
    {
        var c = Preparar().Cliente(true);

        var r = await c.GetAsync("/carrito");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await Json(r);
        Assert.Equal(0, json.GetProperty("lineas").GetArrayLength());
        Assert.Equal(0m, json.GetProperty("totalMxn").GetDecimal());
    }

    // --- PUT ---
    [Fact]
    public async Task PutCreaLaLineaYDevuelveElCarritoConElPrecioDelServidor()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s, costo: 10m);
        var c = s.Cliente(true);

        var r = await c.PutAsJsonAsync(Ruta(d.Slug, v.Id), new { cantidad = 2 });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await Json(r);
        var linea = json.GetProperty("lineas")[0];
        Assert.Equal(d.Slug, linea.GetProperty("disenoSlug").GetString());
        Assert.Equal(v.Id, linea.GetProperty("varianteId").GetGuid());
        Assert.Equal(2, linea.GetProperty("cantidad").GetInt32());
        Assert.Equal(200m, linea.GetProperty("precioUnitarioMxn").GetDecimal());
        Assert.Equal(400m, json.GetProperty("totalMxn").GetDecimal());
    }

    [Fact]
    public async Task UnCampoPrecioEnElCuerpoSeIgnora()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s, costo: 10m);
        var c = s.Cliente(true);

        var r = await c.PutAsJsonAsync(Ruta(d.Slug, v.Id), new { cantidad = 1, precio = 0.01m, precioUnitarioMxn = 0.01m, totalMxn = 0.01m });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(200m, (await Json(r)).GetProperty("lineas")[0].GetProperty("precioUnitarioMxn").GetDecimal());
    }

    [Fact]
    public async Task PutConCantidadFueraDeRangoDa400ConProblemDetails()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        var c = s.Cliente(true);

        var r = await c.PutAsJsonAsync(Ruta(d.Slug, v.Id), new { cantidad = 11 });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        Assert.True((await Json(r)).GetProperty("errores").TryGetProperty("cantidad", out _));
        Assert.Empty(s.Repo.Carritos);
    }

    [Fact]
    public async Task PutSinCantidadDa400()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);

        var r = await s.Cliente(true).PutAsJsonAsync(Ruta(d.Slug, v.Id), new { });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task PutConDisenoOVarianteInvalidosDa400()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        var ajena = s.Repo.AgregarVariante();
        var c = s.Cliente(true);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta("no-existe", v.Id), new { cantidad = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta(d.Slug, Guid.NewGuid()), new { cantidad = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta(d.Slug, ajena.Id), new { cantidad = 1 })).StatusCode);
    }

    [Fact]
    public async Task SinTipoDeCambioPutYGetDan503ConProblemDetails()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        var c = s.Cliente(true);
        await c.PutAsJsonAsync(Ruta(d.Slug, v.Id), new { cantidad = 1 });
        s.Precios.HayTipoCambio = false;

        var put = await c.PutAsJsonAsync(Ruta(d.Slug, v.Id), new { cantidad = 2 });
        var get = await c.GetAsync("/carrito");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, put.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, get.StatusCode);
        Assert.Equal("application/problem+json", get.Content.Headers.ContentType!.MediaType);
        Assert.Equal("tipo_cambio_no_disponible", (await Json(get)).GetProperty("codigo").GetString());
    }

    // --- DELETE ---
    [Fact]
    public async Task DeleteVaciaElCarritoYDa204()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        var c = s.Cliente(true);
        await c.PutAsJsonAsync(Ruta(d.Slug, v.Id), new { cantidad = 1 });

        var r = await c.DeleteAsync("/carrito");
        var despues = await Json(await c.GetAsync("/carrito"));

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(0, despues.GetProperty("lineas").GetArrayLength());
    }

    // --- POST /carrito/fusionar ---
    [Fact]
    public async Task FusionarDevuelveElCarritoYLasOmitidasConMotivo()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        var c = s.Cliente(true);

        var r = await c.PostAsJsonAsync("/carrito/fusionar", new
        {
            lineas = new object[]
            {
                new { disenoSlug = d.Slug, varianteId = v.Id, cantidad = 2, precio = 1 },
                new { disenoSlug = "no-existe", varianteId = v.Id, cantidad = 1 }
            }
        });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await Json(r);
        Assert.Equal(1, json.GetProperty("carrito").GetProperty("lineas").GetArrayLength());
        Assert.Equal(400m, json.GetProperty("carrito").GetProperty("totalMxn").GetDecimal());
        var omitida = Assert.Single(json.GetProperty("omitidas").EnumerateArray());
        Assert.Equal("no-existe", omitida.GetProperty("disenoSlug").GetString());
        Assert.False(string.IsNullOrWhiteSpace(omitida.GetProperty("motivo").GetString()));
    }

    [Fact]
    public async Task FusionarConMasDeVeinteLineasOSinListaDa400()
    {
        var s = Preparar();
        var c = s.Cliente(true);
        var veintiuna = Enumerable.Range(0, 21).Select(_ => new { disenoSlug = "x", varianteId = Guid.NewGuid(), cantidad = 1 }).ToArray();

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/carrito/fusionar", new { lineas = veintiuna })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/carrito/fusionar", new { })).StatusCode);
    }

    [Fact]
    public async Task FusionarSinTipoDeCambioDa503()
    {
        var s = Preparar();
        s.Precios.HayTipoCambio = false;

        var r = await s.Cliente(true).PostAsJsonAsync("/carrito/fusionar", new { lineas = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
    }
}
