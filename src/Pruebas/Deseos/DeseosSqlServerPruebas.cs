using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Infraestructura.Identidad;
using BlackHellHeim.Infraestructura.Persistencia;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Infraestructura.Persistencia;
using BlackHellHeim.Pruebas.Precios;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BlackHellHeim.Pruebas.Deseos;

/// <summary>HU-36: lista de deseos de extremo a extremo contra SQL Server real.</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class DeseosSqlServerPruebas(ContenedorSqlServer sql)
{
    private static readonly DateTimeOffset Ahora = DateTimeOffset.UtcNow;
    private int _variantePrintful = 7000;

    private static ContextoBlackHellHeim Nuevo(string cadena) => new(new DbContextOptionsBuilder<ContextoBlackHellHeim>().UseSqlServer(cadena).Options);

    private Diseno NuevoDiseno(ProductoBase producto, string nombre)
    {
        var arte = ArchivoArte.Crear($"https://a.test/{Guid.NewGuid():N}.png", $"{Guid.NewGuid():N}.png", "image/png", 10, 4500, 5400,
            Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), Ahora);
        var d = Diseno.Crear(nombre, null, Ahora);
        d.AsignarArte(arte, Ahora);
        d.ReemplazarVariantes([Variante.Crear(producto, _variantePrintful++, "Black", "#111111", "M", 10m)], Ahora);
        d.CambiarEstado(EstadoDiseno.Publicado, Ahora);
        return d;
    }

    private async Task<(string Cadena, Guid Ana, Guid Eva)> PrepararAsync(params string[] nombres)
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = Nuevo(cadena);
        await c.Database.MigrateAsync();
        var producto = ProductoBase.Crear(71, "Playera", "T-SHIRT");
        c.ProductosBase.Add(producto);
        c.Disenos.AddRange(nombres.Select(n => NuevoDiseno(producto, n)).ToList());
        var ids = new[] { "ana", "eva" }.Select(n => new Usuario
            { Id = Guid.NewGuid(), UserName = n, NormalizedUserName = n.ToUpperInvariant(), Email = n + "@blackhellheim.test" }).ToList();
        c.Users.AddRange(ids);
        await c.SaveChangesAsync();
        return (cadena, ids[0].Id, ids[1].Id);
    }

    private static (IAsyncDisposable F, Func<Guid?, HttpClient> Cliente) Sitio(string cadena)
    {
        var proveedor = new ProveedorTipoCambioFalso { Tasa = new TasaProveedor(ServicioTipoCambio.Hoy(TimeProvider.System), 18m) };
        var f = FabricaApiPruebas.Con(cadena).WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<IProveedorTipoCambio>(proveedor))));
        return (f, usuaria =>
        {
            var c = f.CreateClient();
            if (usuaria is { } id)
            {
                using var ambito = f.Services.CreateScope();
                c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                    ambito.ServiceProvider.GetRequiredService<IEmisorTokens>().CrearTokenAcceso(new UsuarioIdentidad(id, "u@blackhellheim.test", "Cliente")));
            }

            return c;
        });
    }

    private static async Task<JsonElement> Json(HttpClient c, string ruta) =>
        JsonDocument.Parse(await c.GetStringAsync(ruta)).RootElement.Clone();

    private static List<string> Slugs(JsonElement pagina) =>
        pagina.GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("slug").GetString()!).ToList();

    private static async Task<HttpStatusCode> Poner(HttpClient c, string slug) => (await c.PutAsync($"/deseos/{slug}", null)).StatusCode;

    private Task<int> Filas(string cadena) => sql.ConsultarEscalarAsync<int>(cadena, "SELECT COUNT(*) FROM dbo.ListaDeseos")!;

    private static async Task Sql(string cadena, string texto)
    {
        await using var c = Nuevo(cadena);
        await c.Database.ExecuteSqlRawAsync(texto);
    }

    [Fact]
    public async Task SinSesionLasTresRutasDan401()
    {
        var (cadena, _, _) = await PrepararAsync("Lobo");
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/deseos")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await Poner(c, "lobo"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.DeleteAsync("/deseos/lobo")).StatusCode);
        Assert.Equal(0, await Filas(cadena));
    }

    [Fact]
    public async Task AgregarYQuitarSonIdempotentesYLaListaTraeLosDatosDelCatalogo()
    {
        var (cadena, ana, _) = await PrepararAsync("Lobo", "Calavera");
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(ana);

        Assert.Equal(HttpStatusCode.NoContent, await Poner(c, "lobo"));
        Assert.Equal(HttpStatusCode.NoContent, await Poner(c, "calavera"));
        Assert.Equal(HttpStatusCode.NoContent, await Poner(c, "LOBO"));
        var lista = await Json(c, "/deseos");
        var catalogo = (await Json(c, "/catalogo/playeras")).GetProperty("elementos").EnumerateArray().Single(e => e.GetProperty("slug").GetString() == "lobo");

        Assert.Equal(["calavera", "lobo"], Slugs(lista)); // lo más reciente primero
        Assert.Equal(2, lista.GetProperty("total").GetInt32());
        var lobo = lista.GetProperty("elementos")[1];
        foreach (var campo in new[] { "nombre", "imagenUrl", "precioDesdeMxn" })
            Assert.Equal(catalogo.GetProperty(campo).ToString(), lobo.GetProperty(campo).ToString());
        Assert.Equal(4, lobo.EnumerateObject().Count()); // nada de ids ni costos

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync("/deseos/lobo")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync("/deseos/lobo")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync("/deseos/no-existe")).StatusCode);
        Assert.Equal(["calavera"], Slugs(await Json(c, "/deseos")));
    }

    [Fact]
    public async Task InexistenteYNoPublicadoDan404ConElMismoMensaje()
    {
        var (cadena, ana, _) = await PrepararAsync("Lobo", "Sin Variantes");
        await Sql(cadena, "UPDATE dbo.Disenos SET Estado = 'Borrador' WHERE Slug = 'lobo'; UPDATE dbo.Variantes SET Activa = 0");
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(ana);

        var detalles = new List<string>();
        foreach (var slug in new[] { "no-existe", "lobo", "sin-variantes" })
        {
            var r = await c.PutAsync($"/deseos/{slug}", null);
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            detalles.Add(JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("detail").GetString()!);
        }

        Assert.Single(detalles.Distinct());
        Assert.Equal(0, await Filas(cadena));
    }

    [Fact]
    public async Task UnaUsuariaNoVeNiModificaLaListaDeOtra()
    {
        var (cadena, ana, eva) = await PrepararAsync("Lobo");
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        await Poner(cliente(ana), "lobo");

        Assert.Empty(Slugs(await Json(cliente(eva), "/deseos")));
        Assert.Equal(HttpStatusCode.NoContent, (await cliente(eva).DeleteAsync("/deseos/lobo")).StatusCode);
        Assert.Equal(["lobo"], Slugs(await Json(cliente(ana), "/deseos")));
    }

    [Fact]
    public async Task UnDisenoDespublicadoSeOcultaSeConservaYReaparece()
    {
        var (cadena, ana, _) = await PrepararAsync("Lobo");
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(ana);
        await Poner(c, "lobo");

        await Sql(cadena, "UPDATE dbo.Disenos SET Estado = 'Archivado'");
        var oculta = await Json(c, "/deseos");
        Assert.Empty(Slugs(oculta));
        Assert.Equal(0, oculta.GetProperty("total").GetInt32());
        Assert.Equal(1, await Filas(cadena));

        await Sql(cadena, "UPDATE dbo.Disenos SET Estado = 'Publicado'");
        Assert.Equal(["lobo"], Slugs(await Json(c, "/deseos")));
    }

    [Theory]
    [InlineData("pagina=0")]
    [InlineData("tamano=0")]
    [InlineData("tamano=51")]
    public async Task PaginacionFueraDeRangoDa400(string consulta)
    {
        var (cadena, ana, _) = await PrepararAsync();
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;

        Assert.Equal(HttpStatusCode.BadRequest, (await cliente(ana).GetAsync("/deseos?" + consulta)).StatusCode);
    }

    [Fact]
    public async Task ElMaximoSeRespetaAunEnParaleloYLosOcultosNoOcupanLugar()
    {
        var nombres = Enumerable.Range(1, 106).Select(i => $"Diseno {i:000}").ToArray();
        var (cadena, ana, _) = await PrepararAsync(nombres);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(ana);
        for (var i = 1; i <= 95; i++) Assert.Equal(HttpStatusCode.NoContent, await Poner(c, $"diseno-{i:000}"));

        var paralelo = await Task.WhenAll(Enumerable.Range(96, 10).Select(i => Poner(c, $"diseno-{i:000}")));

        Assert.Equal(5, paralelo.Count(e => e == HttpStatusCode.NoContent));
        Assert.Equal(5, paralelo.Count(e => e == HttpStatusCode.Conflict));
        Assert.Equal(100, await Filas(cadena));
        Assert.Equal(HttpStatusCode.NoContent, await Poner(c, "diseno-001")); // repetir con la lista llena no falla
        Assert.Equal(HttpStatusCode.Conflict, await Poner(c, "diseno-106"));
        var ultima = await Json(c, "/deseos?pagina=3&tamano=50");
        Assert.Empty(Slugs(ultima));
        Assert.Equal(100, ultima.GetProperty("total").GetInt32());

        await Sql(cadena, "UPDATE dbo.Disenos SET Estado = 'Archivado' WHERE Slug = 'diseno-001'");
        Assert.Equal(HttpStatusCode.NoContent, await Poner(c, "diseno-106"));
    }

    [Fact]
    public async Task VeinteAltasSimultaneasDelMismoDisenoDejanUnaFila()
    {
        var (cadena, ana, _) = await PrepararAsync("Lobo");
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(ana);

        var estados = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Poner(c, "lobo")));

        Assert.All(estados, e => Assert.Equal(HttpStatusCode.NoContent, e));
        Assert.Equal(1, await Filas(cadena));
    }

    [Fact]
    public async Task LaMigracionEsAditivaConDatosYBorrarLaUsuariaBorraSuLista()
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = Nuevo(cadena);
        var migrador = c.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrador.MigrateAsync("AgregarCodigosCreadora");
        var producto = ProductoBase.Crear(71, "Playera", "T-SHIRT");
        var diseno = NuevoDiseno(producto, "Lobo");
        var usuaria = new Usuario { Id = Guid.NewGuid(), UserName = "ana", NormalizedUserName = "ANA" };
        c.AddRange(producto, diseno, usuaria);
        await c.SaveChangesAsync();

        await migrador.MigrateAsync();
        await c.Database.ExecuteSqlAsync($"INSERT dbo.ListaDeseos (UsuarioId, DisenoId, CreadoUtc) VALUES ({usuaria.Id}, {diseno.Id}, SYSUTCDATETIME())");
        await c.Database.ExecuteSqlAsync($"DELETE dbo.AspNetUsers WHERE Id = {usuaria.Id}");

        Assert.Equal(0, await Filas(cadena));
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(cadena, "SELECT COUNT(*) FROM dbo.Disenos"));
    }
}
