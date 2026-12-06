using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>HU-34: historial paginado y detalle por HTTP (aislamiento, orden, límites y campos publicados).</summary>
public class HistorialPedidosPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private static readonly DateTimeOffset Base = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed record Sitio(RepositorioCarritosEnMemoria Catalogo, RepositorioPedidosEnMemoria Pedidos, Func<Guid?, HttpClient> Cliente);

    private Sitio Preparar()
    {
        var catalogo = new RepositorioCarritosEnMemoria();
        var pedidos = new RepositorioPedidosEnMemoria();
        var f = fabrica.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<IRepositorioCarritos>(catalogo);
            s.AddSingleton<IRepositorioPedidos>(pedidos);
        }));
        return new Sitio(catalogo, pedidos, usuaria =>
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

    private static Pedido Sembrar(Sitio s, Guid usuaria, int minutos)
    {
        var d = s.Catalogo.AgregarDiseno("calavera" + s.Catalogo.Disenos.Count);
        var m = s.Catalogo.AgregarVariante("Black", "M");
        var l = s.Catalogo.AgregarVariante("White", "L");
        s.Catalogo.Relacionar(d, m);
        s.Catalogo.Relacionar(d, l);
        var p = Pedido.Crear(usuaria, Guid.NewGuid().ToString("N"), new string('a', 64),
            [new LineaNuevaPedido(d.Id, m.Id, 2, 200m), new LineaNuevaPedido(d.Id, l.Id, 3, 250m)],
            new EnvioPedido("STANDARD", "Envío estándar", 5, 9, 179m),
            new DomicilioPedido("Ana", "5512345678", "Calle 1", "CDMX", "CDMX", "06600"), Base.AddMinutes(minutos));
        s.Pedidos.Pedidos.Add(p);
        return p;
    }

    private static async Task<JsonElement> Json(HttpClient c, string ruta)
    {
        var r = await c.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static List<Guid> Ids(JsonElement pagina) => [.. pagina.GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("id").GetGuid())];

    private static string[] Campos(JsonElement e) => [.. e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task SinSesionElListadoResponde401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await Preparar().Cliente(null).GetAsync("/pedidos")).StatusCode);

    [Fact]
    public async Task SinPedidosDevuelveListaVaciaConLosValoresPorOmision()
    {
        var j = await Json(Preparar().Cliente(Guid.NewGuid()), "/pedidos");

        Assert.Empty(Ids(j));
        Assert.Equal((1, 10, 0), (j.GetProperty("pagina").GetInt32(), j.GetProperty("tamano").GetInt32(), j.GetProperty("total").GetInt32()));
    }

    [Fact]
    public async Task CadaUsuariaVeSoloSusPedidosDelMasRecienteAlMasAntiguo()
    {
        var s = Preparar();
        var (ana, beto) = (Guid.NewGuid(), Guid.NewGuid());
        var medio = Sembrar(s, ana, 10);
        var viejo = Sembrar(s, ana, 0);
        var nuevo = Sembrar(s, ana, 20);
        var ajeno = Sembrar(s, beto, 30);

        var deAna = await Json(s.Cliente(ana), "/pedidos");
        var deBeto = await Json(s.Cliente(beto), "/pedidos");

        Assert.Equal([nuevo.Id, medio.Id, viejo.Id], Ids(deAna));
        Assert.Equal(3, deAna.GetProperty("total").GetInt32());
        Assert.Equal([ajeno.Id], Ids(deBeto));
        Assert.Equal(1, deBeto.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task PaginaConTotalYFueraDeRangoQuedaVacia()
    {
        var s = Preparar();
        var ana = Guid.NewGuid();
        var sembrados = Enumerable.Range(0, 12).Select(i => Sembrar(s, ana, i).Id).Reverse().ToList();
        var c = s.Cliente(ana);

        Assert.Equal(sembrados.Take(10), Ids(await Json(c, "/pedidos")));
        var segunda = await Json(c, "/pedidos?pagina=2&tamano=5");
        Assert.Equal(sembrados.Skip(5).Take(5), Ids(segunda));
        Assert.Equal((2, 5, 12), (segunda.GetProperty("pagina").GetInt32(), segunda.GetProperty("tamano").GetInt32(), segunda.GetProperty("total").GetInt32()));
        Assert.Equal(12, Ids(await Json(c, "/pedidos?tamano=50")).Count);
        Assert.Empty(Ids(await Json(c, "/pedidos?pagina=4&tamano=5")));
        var enorme = await Json(c, $"/pedidos?pagina={int.MaxValue}&tamano=50"); // el salto no cabe en int: no debe volver a la página 1
        Assert.Empty(Ids(enorme));
        Assert.Equal(12, enorme.GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("pagina=0")]
    [InlineData("pagina=-1")]
    [InlineData("tamano=0")]
    [InlineData("tamano=51")]
    public async Task LosParametrosFueraDeLimitesDan400ConProblemDetails(string consulta)
    {
        var r = await Preparar().Cliente(Guid.NewGuid()).GetAsync("/pedidos?" + consulta);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task UnParametroNoNumericoDa400() => // 400 del enlazador, sin cuerpo: igual que en /catalogo/playeras
        Assert.Equal(HttpStatusCode.BadRequest, (await Preparar().Cliente(Guid.NewGuid()).GetAsync("/pedidos?pagina=abc")).StatusCode);

    [Fact]
    public async Task ElElementoDelListadoSoloPublicaElResumen()
    {
        var s = Preparar();
        var ana = Guid.NewGuid();
        Sembrar(s, ana, 0);

        var e = (await Json(s.Cliente(ana), "/pedidos")).GetProperty("elementos")[0];

        Assert.Equal(["creadoUtc", "estado", "id", "lineas", "piezas", "totalMxn"], Campos(e));
        Assert.Equal("PendientePago", e.GetProperty("estado").GetString());
        Assert.Equal((2, 5, 1329m), (e.GetProperty("lineas").GetInt32(), e.GetProperty("piezas").GetInt32(), e.GetProperty("totalMxn").GetDecimal()));
        Assert.Equal(Base, e.GetProperty("creadoUtc").GetDateTimeOffset());
    }

    [Fact]
    public async Task ElDetalleTraeNombreTallaColorYFechaDePagoSinCamposInternos()
    {
        var s = Preparar();
        var ana = Guid.NewGuid();
        var p = Sembrar(s, ana, 0);
        var c = s.Cliente(ana);

        var pendiente = await Json(c, $"/pedidos/{p.Id}");
        p.MarcarPagado(Base.AddHours(1));
        var pagado = await Json(c, $"/pedidos/{p.Id}");

        Assert.Equal(["codigoCreadora", "creadoUtc", "domicilio", "envioMxn", "envios", "estado", "id", "lineas", "metodoEnvioNombre", "pagadoUtc", "subtotalMxn", "totalMxn"], Campos(pagado));
        var linea = pagado.GetProperty("lineas")[0];
        Assert.Equal(["cantidad", "color", "disenoNombre", "disenoSlug", "precioUnitarioMxn", "talla", "varianteId"], Campos(linea));
        Assert.Equal(("Diseño calavera0", "Black", "M"), (linea.GetProperty("disenoNombre").GetString(), linea.GetProperty("color").GetString(), linea.GetProperty("talla").GetString()));
        Assert.Equal(JsonValueKind.Null, pendiente.GetProperty("pagadoUtc").ValueKind);
        Assert.Equal(Base.AddHours(1), pagado.GetProperty("pagadoUtc").GetDateTimeOffset());
    }
}
