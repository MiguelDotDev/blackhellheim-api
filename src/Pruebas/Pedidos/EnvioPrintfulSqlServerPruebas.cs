using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Notificaciones;
using BlackHellHeim.Infraestructura.Pedidos;
using Microsoft.Extensions.Logging.Abstractions;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Identidad;
using BlackHellHeim.Infraestructura.Persistencia;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Infraestructura.Persistencia;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>
/// HU-32 de extremo a extremo con SQL Server real: eventos <c>shipment_sent</c> SIMULADOS y firmados con el algoritmo de HU-22
/// (HMAC-SHA256 del cuerpo, hex, cabecera x-pf-webhook-signature). Ninguno proviene de Printful.
/// </summary>
[Collection(ColeccionSqlServer.Nombre)]
public class EnvioPrintfulSqlServerPruebas(ContenedorSqlServer sql)
{
    private static readonly DateTimeOffset Ahora = DateTimeOffset.UtcNow;
    private static readonly string Secreto = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    private static ContextoBlackHellHeim Nuevo(string cadena) => new(new DbContextOptionsBuilder<ContextoBlackHellHeim>().UseSqlServer(cadena).Options);

    private static string Firma(string cuerpo, string? secreto = null) =>
        Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(secreto ?? Secreto), Encoding.UTF8.GetBytes(cuerpo))).ToLowerInvariant();

    private static string Cuerpo(Guid pedido, string envio = "9001", string url = "https://tracking.test/9001", string guia = "GUIA-9001", string ocurrio = "2026-12-05T18:00:01Z") =>
        "{\"type\":\"shipment_sent\",\"occurred_at\":\"" + ocurrio + "\",\"retries\":0,\"store_id\":1,\"data\":{\"shipment\":{\"id\":" + envio
        + ",\"status\":\"shipped\",\"tracking_number\":\"" + guia + "\",\"tracking_url\":\"" + url + "\",\"ship_date\":\"2026-12-05\",\"shipped_at\":\"2026-12-05T18:00:00Z\",\"reshipment\":false},"
        + "\"order\":{\"id\":1,\"external_id\":\"" + pedido.ToString("N") + "\",\"status\":\"fulfilled\"}}}";

    private static async Task<HttpResponseMessage> Enviar(HttpClient c, string cuerpo, string? firma = null)
    {
        var m = new HttpRequestMessage(HttpMethod.Post, "/webhooks/printful") { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
        m.Headers.Add("x-pf-webhook-signature", firma ?? Firma(cuerpo));
        return await c.SendAsync(m);
    }

    private sealed record Escenario(string Cadena, Guid Ana, Guid Testigo);

    private async Task<Escenario> PrepararAsync()
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = Nuevo(cadena);
        await c.Database.MigrateAsync();
        var producto = ProductoBase.Crear(71, "Playera", "T-SHIRT");
        var arte = ArchivoArte.Crear("https://a.test/a.png", "a.png", "image/png", 10, 4500, 5400, new string('a', 64), Ahora);
        var diseno = Diseno.Crear("Lobo", null, Ahora);
        diseno.AsignarArte(arte, Ahora);
        diseno.ReemplazarVariantes([Variante.Crear(producto, 7000, "Black", "#111111", "M", 10m)], Ahora);
        var ana = new Usuario { Id = Guid.NewGuid(), UserName = "ana", NormalizedUserName = "ANA", Email = "ana@blackhellheim.test" };
        c.AddRange(producto, diseno);
        c.Users.Add(ana);
        await c.SaveChangesAsync();
        return new Escenario(cadena, ana.Id, Guid.Empty);
    }

    private static async Task<Guid> Sembrar(string cadena, Guid usuaria, EstadoPedido estado)
    {
        await using var c = Nuevo(cadena);
        var d = await c.Disenos.Include(x => x.Variantes).SingleAsync();
        var p = Pedido.Crear(usuaria, Guid.NewGuid().ToString("N"), new string('a', 64), [new LineaNuevaPedido(d.Id, d.Variantes.First().Id, 1, 300m)],
            new EnvioPedido("STANDARD", "Estándar", 3, 7, 99m), new DomicilioPedido("Destinataria Secreta", "5555555555", "Calle Secreta 1", "CDMX", "CDMX", "01000"), Ahora);
        AdminPedidosPruebas.Avanzar(p, estado);
        c.Pedidos.Add(p);
        await c.SaveChangesAsync();
        return p.Id;
    }

    private static (HttpClient Anonimo, Func<Guid, string, HttpClient> Con, IAsyncDisposable Fabrica) Sitio(string cadena)
    {
        var f = FabricaApiPruebas.Con(cadena).WithWebHostBuilder(b =>
        {
            b.UseSetting("Salida:Activa", "false");
            b.UseSetting("Printful:SecretoWebhook", Secreto);
        });
        HttpClient Con(Guid usuario, string rol)
        {
            var c = f.CreateClient();
            using var a = f.Services.CreateScope();
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                a.ServiceProvider.GetRequiredService<IEmisorTokens>().CrearTokenAcceso(new UsuarioIdentidad(usuario, "u@blackhellheim.test", rol)));
            return c;
        }

        return (f.CreateClient(), Con, f);
    }

    private Task<int> Contar(string cadena, string tabla, string donde = "1=1") => sql.ConsultarEscalarAsync<int>(cadena, $"SELECT COUNT(*) FROM dbo.{tabla} WHERE {donde}");

    private Task<string> Estado(string cadena, Guid pedido) => sql.ConsultarEscalarAsync<string>(cadena, $"SELECT Estado FROM dbo.Pedidos WHERE Id = '{pedido}'");

    /// <summary>La cola de avisos es ordenada: cuando llega el aviso del testigo, lo anterior ya se procesó.</summary>
    private async Task EsperarAvisosAsync(string cadena, Guid usuaria)
    {
        var testigo = await Sembrar(cadena, usuaria, EstadoPedido.PendientePago);
        await using var c = Nuevo(cadena);
        var p = await c.Pedidos.SingleAsync(x => x.Id == testigo);
        p.Cancelar(Ahora);
        await c.SaveChangesAsync();
        for (var i = 0; i < 200 && await Contar(cadena, "Notificaciones", $"PedidoId = '{testigo}'") == 0; i++) await Task.Delay(50);
    }

    [Fact]
    public async Task UnEnvioFirmadoMarcaEnviadoGuardaElSeguimientoAvisaUnaVezYPermiteEntregar()
    {
        var e = await PrepararAsync();
        var pedido = await Sembrar(e.Cadena, e.Ana, EstadoPedido.Pagado);
        var (http, con, f) = Sitio(e.Cadena);
        await using var fabrica = f;
        var cuerpo = Cuerpo(pedido);

        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, cuerpo)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, cuerpo)).StatusCode); // reentrega idéntica (HU-22)
        // Mismo paquete en un evento distinto (otro occurred_at): HU-22 lo procesa, HU-32 lo reconoce.
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, Cuerpo(pedido, guia: "OTRA", ocurrio: "2026-12-05T19:00:00Z"))).StatusCode);

        Assert.Equal("Enviado", await Estado(e.Cadena, pedido));
        Assert.Equal(1, await Contar(e.Cadena, "SeguimientosEnvio"));
        Assert.Equal("GUIA-9001", await sql.ConsultarEscalarAsync<string>(e.Cadena, "SELECT Numero FROM dbo.SeguimientosEnvio"));
        await EsperarAvisosAsync(e.Cadena, e.Ana);
        Assert.Equal(1, await Contar(e.Cadena, "Notificaciones", $"PedidoId = '{pedido}'"));

        var dto = JsonDocument.Parse(await con(e.Ana, "Cliente").GetStringAsync($"/pedidos/{pedido}")).RootElement;
        var envio = Assert.Single(dto.GetProperty("envios").EnumerateArray());
        Assert.Equal(("GUIA-9001", "https://tracking.test/9001"), (envio.GetProperty("numero").GetString(), envio.GetProperty("url").GetString()));
        Assert.Equal(JsonValueKind.Null, envio.GetProperty("transportista").ValueKind);
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 18, 0, 0, TimeSpan.Zero), envio.GetProperty("enviadoUtc").GetDateTimeOffset());

        // HU-38: desde Enviado, «entregar» ahora funciona (antes respondía 409 para todo pedido).
        var admin = con(Guid.NewGuid(), "Administrador");
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/admin/pedidos/{pedido}/entregar", null)).StatusCode);
        Assert.Equal("Entregado", await Estado(e.Cadena, pedido));
    }

    [Fact]
    public async Task EventosSimultaneosDeVariosPaquetesYDelMismoPaqueteNoDanErrorNiDuplican()
    {
        var e = await PrepararAsync();
        var (http, _, f) = Sitio(e.Cadena);
        await using var fabrica = f;
        var variosPaquetes = await Sembrar(e.Cadena, e.Ana, EstadoPedido.EnProduccion);
        var mismoPaquete = await Sembrar(e.Cadena, e.Ana, EstadoPedido.Pagado);

        var distintos = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Task.Run(() => Enviar(http, Cuerpo(variosPaquetes, envio: (100 + i).ToString())))));
        var repetidos = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Task.Run(() =>
            Enviar(http, Cuerpo(mismoPaquete, ocurrio: $"2026-12-05T18:00:{i:00}Z")))));

        Assert.All(distintos.Concat(repetidos), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(10, await Contar(e.Cadena, "SeguimientosEnvio", $"PedidoId = '{variosPaquetes}'"));
        Assert.Equal(1, await Contar(e.Cadena, "SeguimientosEnvio", $"PedidoId = '{mismoPaquete}'"));
        Assert.Equal(("Enviado", "Enviado"), (await Estado(e.Cadena, variosPaquetes), await Estado(e.Cadena, mismoPaquete)));
        await EsperarAvisosAsync(e.Cadena, e.Ana);
        Assert.Equal(1, await Contar(e.Cadena, "Notificaciones", $"PedidoId = '{variosPaquetes}'"));
        Assert.Equal(1, await Contar(e.Cadena, "Notificaciones", $"PedidoId = '{mismoPaquete}'"));
    }

    [Fact]
    public async Task FueraDeOrdenNoRetrocedeIgnoraLoQueNoCorrespondeYAceptaPedidosDesconocidos()
    {
        var e = await PrepararAsync();
        var (http, _, f) = Sitio(e.Cadena);
        await using var fabrica = f;
        var entregado = await Sembrar(e.Cadena, e.Ana, EstadoPedido.Entregado);
        var cancelado = await Sembrar(e.Cadena, e.Ana, EstadoPedido.Cancelado);
        var pendiente = await Sembrar(e.Cadena, e.Ana, EstadoPedido.PendientePago);

        foreach (var id in new[] { entregado, cancelado, pendiente, Guid.NewGuid() })
            Assert.Equal(HttpStatusCode.OK, (await Enviar(http, Cuerpo(id))).StatusCode);
        var ajeno = Cuerpo(Guid.NewGuid()).Replace(Guid.NewGuid().ToString("N"), "x").Replace("\"external_id\":\"", "\"external_id\":\"tienda-ajena-");
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, ajeno)).StatusCode);

        Assert.Equal(("Entregado", "Cancelado", "PendientePago"), (await Estado(e.Cadena, entregado), await Estado(e.Cadena, cancelado), await Estado(e.Cadena, pendiente)));
        Assert.Equal(1, await Contar(e.Cadena, "SeguimientosEnvio")); // solo el paquete extra del pedido ya Entregado
        Assert.Equal(5, await Contar(e.Cadena, "EventosWebhook", "Estado = 'Procesado'"));
    }

    [Fact]
    public async Task UnaFirmaInvalidaSeRechazaSinTocarNada()
    {
        var e = await PrepararAsync();
        var pedido = await Sembrar(e.Cadena, e.Ana, EstadoPedido.Pagado);
        var (http, _, f) = Sitio(e.Cadena);
        await using var fabrica = f;
        var cuerpo = Cuerpo(pedido);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Enviar(http, cuerpo, Firma(cuerpo, "ABCD"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Enviar(http, cuerpo, Firma(cuerpo + " "))).StatusCode);

        Assert.Equal("Pagado", await Estado(e.Cadena, pedido));
        Assert.Equal(0, await Contar(e.Cadena, "SeguimientosEnvio"));
        Assert.Equal(0, await Contar(e.Cadena, "EventosWebhook"));
    }

    [Theory]
    [InlineData("http://tracking.test/x")]
    [InlineData("https://user:clave@tracking.test/x")]
    [InlineData("javascript:alert(1)")]
    public async Task UnaUrlNoHttpsOConCredencialesSeDescartaPeroElPedidoPasaAEnviado(string url)
    {
        var e = await PrepararAsync();
        var pedido = await Sembrar(e.Cadena, e.Ana, EstadoPedido.EnProduccion);
        var (http, con, f) = Sitio(e.Cadena);
        await using var fabrica = f;

        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, Cuerpo(pedido, url: url))).StatusCode);

        Assert.Equal("Enviado", await Estado(e.Cadena, pedido));
        Assert.Equal(1, await Contar(e.Cadena, "SeguimientosEnvio", "UrlRastreo IS NULL AND Numero = 'GUIA-9001'"));
        var dto = JsonDocument.Parse(await con(e.Ana, "Cliente").GetStringAsync($"/pedidos/{pedido}")).RootElement;
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("envios")[0].GetProperty("url").ValueKind);
    }

    [Fact]
    public async Task ElListadoDePedidosNoCambiaNiTraeEnvios()
    {
        var e = await PrepararAsync();
        var pedido = await Sembrar(e.Cadena, e.Ana, EstadoPedido.Pagado);
        var (http, con, f) = Sitio(e.Cadena);
        await using var fabrica = f;
        await Enviar(http, Cuerpo(pedido));

        var lista = JsonDocument.Parse(await con(e.Ana, "Cliente").GetStringAsync("/pedidos")).RootElement;

        var item = lista.GetProperty("elementos")[0];
        Assert.False(item.TryGetProperty("envios", out var _envios));
        Assert.Equal("Enviado", item.GetProperty("estado").GetString());
    }

    private sealed class AvisoNulo : IAvisoCambioPedido
    {
        public int Avisos { get; private set; }
        public void Avisar(AvisoPedido aviso) => Avisos++;
    }

    [Fact]
    public async Task DosContextosQueRegistranElMismoPaqueteALaVezGanaUnoYElOtroRecibeConflictoSinExcepcion()
    {
        var e = await PrepararAsync();
        var pedido = await Sembrar(e.Cadena, e.Ana, EstadoPedido.Pagado);
        await using var a = Nuevo(e.Cadena);
        await using var b = Nuevo(e.Cadena);
        var (avisoA, avisoB) = (new AvisoNulo(), new AvisoNulo());
        var (repoA, repoB) = (new RepositorioPedidos(a, avisoA, NullLogger<RepositorioPedidos>.Instance), new RepositorioPedidos(b, avisoB, NullLogger<RepositorioPedidos>.Instance));
        var (pa, pb) = ((await repoA.ObtenerPorIdAsync(pedido, default))!, (await repoB.ObtenerPorIdAsync(pedido, default))!); // ambos leen antes de que alguno guarde
        var datos = new DatosEnvio("9001", null, "G", null, Ahora);
        pa.RegistrarEnvio(datos, Ahora);
        pb.RegistrarEnvio(datos, Ahora);

        Assert.True(await repoA.GuardarAsync(pa, null, default));
        Assert.False(await repoB.GuardarAsync(pb, null, default)); // choque de concurrencia del Estado (token) y/o índice único: ambos → false

        Assert.Equal((1, 0), (avisoA.Avisos, avisoB.Avisos));
        Assert.Equal(1, await Contar(e.Cadena, "SeguimientosEnvio"));
    }

    [Fact]
    public async Task DosContextosQueSoloAgreganElMismoPaqueteSobreUnPedidoYaEnviadoChocanPorElIndiceUnico()
    {
        var e = await PrepararAsync();
        var pedido = await Sembrar(e.Cadena, e.Ana, EstadoPedido.Enviado); // el Estado no cambia: el único freno es el índice único
        await using var a = Nuevo(e.Cadena);
        await using var b = Nuevo(e.Cadena);
        var (repoA, repoB) = (new RepositorioPedidos(a, new AvisoNulo(), NullLogger<RepositorioPedidos>.Instance), new RepositorioPedidos(b, new AvisoNulo(), NullLogger<RepositorioPedidos>.Instance));
        var (pa, pb) = ((await repoA.ObtenerPorIdAsync(pedido, default))!, (await repoB.ObtenerPorIdAsync(pedido, default))!);
        var datos = new DatosEnvio("9001", null, "G", null, Ahora);
        pa.RegistrarEnvio(datos, Ahora);
        pb.RegistrarEnvio(datos, Ahora);

        Assert.True(await repoA.GuardarAsync(pa, null, default));
        Assert.False(await repoB.GuardarAsync(pb, null, default));

        Assert.Equal(1, await Contar(e.Cadena, "SeguimientosEnvio"));
    }
}
