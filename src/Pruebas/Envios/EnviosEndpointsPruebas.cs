using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Envios;

/// <summary>T006 y T009 por HTTP: la ruta exige sesión, devuelve DTO, ProblemDetails coherentes y no filtra detalles del proveedor.</summary>
public class EnviosEndpointsPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private sealed record Sitio(
        RepositorioCarritosEnMemoria Repo, CalculadoraPreciosFalsa Precios, ProveedorEnviosFalso Proveedor, Func<bool, HttpClient> Cliente);

    private Sitio Preparar()
    {
        var repo = new RepositorioCarritosEnMemoria();
        var precios = new CalculadoraPreciosFalsa();
        var proveedor = new ProveedorEnviosFalso();
        var cache = new CacheCotizacionesFalsa();
        var f = fabrica.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<IRepositorioCarritos>(repo);
            s.AddSingleton<ICalculadoraPrecios>(precios);
            s.AddSingleton<IProveedorImpresion>(proveedor);
            s.AddSingleton<ICacheCotizacionesEnvio>(cache);
        }));
        return new Sitio(repo, precios, proveedor, conSesion =>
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

    private static (RepositorioCarritosEnMemoria.DisenoFalso D, RepositorioCarritosEnMemoria.VarianteFalsa V) Sembrar(Sitio s)
    {
        var d = s.Repo.AgregarDiseno("calavera");
        var v = s.Repo.AgregarVariante();
        s.Repo.Relacionar(d, v);
        return (d, v);
    }

    private static object Cuerpo(string slug, Guid variante, int cantidad = 2, string cp = "06600") => new
    {
        domicilio = new { estado = "Ciudad de México", ciudad = "Ciudad de México", codigoPostal = cp },
        lineas = new[] { new { disenoSlug = slug, varianteId = variante, cantidad } }
    };

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task SinSesionResponde401SinLlamarAPrintful()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);

        var r = await s.Cliente(false).PostAsJsonAsync("/envios/cotizar", Cuerpo(d.Slug, v.Id));

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Empty(s.Proveedor.Solicitudes);
    }

    [Fact]
    public async Task SinEstadoNiCodigoPostalExistenteCotizaIgual()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);

        var r = await s.Cliente(true).PostAsJsonAsync("/envios/cotizar", new
        {
            domicilio = new { ciudad = "Mérida", codigoPostal = "00000" },
            lineas = new[] { new { disenoSlug = d.Slug, varianteId = v.Id, cantidad = 1 } }
        });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task ConSesionDevuelveLosMetodosConElContratoYElCostoDelServidor()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);

        var r = await s.Cliente(true).PostAsJsonAsync("/envios/cotizar", Cuerpo(d.Slug, v.Id));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var m = (await Json(r))[0];
        Assert.Equal("STANDARD", m.GetProperty("id").GetString());
        Assert.Equal("Envío estándar", m.GetProperty("nombre").GetString());
        Assert.Equal(3, m.GetProperty("diasMinimos").GetInt32());
        Assert.Equal(7, m.GetProperty("diasMaximos").GetInt32());
        Assert.Equal(179, m.GetProperty("costoMxn").GetInt32());
        Assert.Equal(OpcionesEnvio.TextoAviso, m.GetProperty("avisoAduanal").GetString());
    }

    [Fact]
    public async Task UnCampoDeCostoEnElCuerpoSeIgnora()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        var cuerpo = new
        {
            domicilio = new { estado = "CDMX", ciudad = "CDMX", codigoPostal = "06600" },
            lineas = new[] { new { disenoSlug = d.Slug, varianteId = v.Id, cantidad = 1, costoMxn = 1, precio = 0.01m } },
            costoMxn = 1
        };

        var r = await s.Cliente(true).PostAsJsonAsync("/envios/cotizar", cuerpo);

        Assert.Equal(179, (await Json(r))[0].GetProperty("costoMxn").GetInt32());
    }

    [Fact]
    public async Task SinMetodosDisponiblesDevuelve200ConListaVacia()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        s.Proveedor.Tarifas.Clear();

        var r = await s.Cliente(true).PostAsJsonAsync("/envios/cotizar", Cuerpo(d.Slug, v.Id));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(0, (await Json(r)).GetArrayLength());
    }

    // --- 400 ---
    private async Task<(HttpResponseMessage R, JsonElement J, Sitio S)> Rechazo(Func<Sitio, (RepositorioCarritosEnMemoria.DisenoFalso D, RepositorioCarritosEnMemoria.VarianteFalsa V), object> cuerpo)
    {
        var s = Preparar();
        var par = Sembrar(s);
        var r = await s.Cliente(true).PostAsJsonAsync("/envios/cotizar", cuerpo(s, par));
        return (r, await Json(r), s);
    }

    [Theory]
    [InlineData("0660", "domicilio.codigoPostal")]
    [InlineData("0660A", "domicilio.codigoPostal")]
    public async Task UnCodigoPostalInvalidoDa400ConProblemDetailsSinLlamarAPrintful(string cp, string campo)
    {
        var (r, j, s) = await Rechazo((_, p) => Cuerpo(p.D.Slug, p.V.Id, cp: cp));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        Assert.True(j.GetProperty("errores").TryGetProperty(campo, out _));
        Assert.Empty(s.Proveedor.Solicitudes);
    }

    [Fact]
    public async Task SinLineasDa400()
    {
        var (r, j, s) = await Rechazo((_, _) => new { domicilio = new { estado = "a", ciudad = "b", codigoPostal = "06600" }, lineas = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True(j.GetProperty("errores").TryGetProperty("lineas", out _));
        Assert.Empty(s.Proveedor.Solicitudes);
    }

    [Fact]
    public async Task UnCuerpoSinDomicilioNiLineasDa400ConProblemDetails()
    {
        var (r, j, s) = await Rechazo((_, _) => new { });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var errores = j.GetProperty("errores");
        Assert.True(errores.TryGetProperty("domicilio.codigoPostal", out _) && errores.TryGetProperty("lineas", out _));
        Assert.Empty(s.Proveedor.Solicitudes);
    }

    [Fact]
    public async Task UnDomicilioNuloDa400SinErrorInterno()
    {
        var (r, j, s) = await Rechazo((_, p) => new { domicilio = (object?)null, lineas = new[] { new { disenoSlug = p.D.Slug, varianteId = p.V.Id, cantidad = 1 } } });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True(j.GetProperty("errores").TryGetProperty("domicilio", out _));
        Assert.Empty(s.Proveedor.Solicitudes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public async Task UnaCantidadFueraDeRangoDa400(int cantidad)
    {
        var (r, j, _) = await Rechazo((_, p) => Cuerpo(p.D.Slug, p.V.Id, cantidad));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True(j.GetProperty("errores").TryGetProperty("lineas[0].cantidad", out _));
    }

    [Fact]
    public async Task UnDisenoOUnaVarianteInexistentesDan400SinLlamarAPrintful()
    {
        var (r1, j1, s1) = await Rechazo((_, p) => Cuerpo("no-existe", p.V.Id));
        var (r2, j2, s2) = await Rechazo((_, p) => Cuerpo(p.D.Slug, Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.BadRequest, r1.StatusCode);
        Assert.True(j1.GetProperty("errores").TryGetProperty("lineas[0].disenoSlug", out _));
        Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);
        Assert.True(j2.GetProperty("errores").TryGetProperty("lineas[0].varianteId", out _));
        Assert.Empty(s1.Proveedor.Solicitudes);
        Assert.Empty(s2.Proveedor.Solicitudes);
    }

    // --- Fallas del proveedor y del tipo de cambio ---
    [Theory]
    [InlineData(TipoError.ProveedorFallo, 502)]
    [InlineData(TipoError.ProveedorSaturado, 503)]
    [InlineData(TipoError.ProveedorTiempoAgotado, 504)]
    public async Task LasFallasDelProveedorSeTraducenSinExponerDetallesInternos(TipoError tipo, int estado)
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        s.Proveedor.Falla = new ExcepcionCasoDeUso(tipo switch
        {
            TipoError.ProveedorSaturado => ErrorUniforme.ProveedorSaturado(7, "interno"),
            TipoError.ProveedorTiempoAgotado => ErrorUniforme.ProveedorTiempoAgotado("interno"),
            _ => ErrorUniforme.ProveedorFallo("interno")
        });

        var r = await s.Cliente(true).PostAsJsonAsync("/envios/cotizar", Cuerpo(d.Slug, v.Id));

        Assert.Equal(estado, (int)r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        var j = await Json(r);
        Assert.Equal(estado, j.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(j.GetProperty("idCorrelacion").GetString()));
        Assert.Equal(tipo == TipoError.ProveedorSaturado, j.TryGetProperty("retryAfter", out var ra) && ra.GetInt32() == 7);
        Assert.DoesNotContain("Printful", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SinTipoDeCambioResponde503ConProblemDetails()
    {
        var s = Preparar();
        var (d, v) = Sembrar(s);
        s.Precios.HayTipoCambio = false;

        var r = await s.Cliente(true).PostAsJsonAsync("/envios/cotizar", Cuerpo(d.Slug, v.Id));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal("tipo_cambio_no_disponible", (await Json(r)).GetProperty("codigo").GetString());
        Assert.Empty(s.Proveedor.Solicitudes);
    }
}
