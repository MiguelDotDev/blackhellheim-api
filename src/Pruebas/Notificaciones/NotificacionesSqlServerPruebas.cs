using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Notificaciones;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Webhooks;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Notificaciones;
using BlackHellHeim.Dominio.Pagos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Identidad;
using BlackHellHeim.Infraestructura.Persistencia;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Infraestructura.Persistencia;
using Mediator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BlackHellHeim.Pruebas.Notificaciones;

/// <summary>HU-35: bandeja, gancho de pedidos y push de extremo a extremo contra SQL Server real; solo el servicio de push es un doble.</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class NotificacionesSqlServerPruebas(ContenedorSqlServer sql)
{
    private const string Suscripcion = "/notificaciones/push/suscripcion";
    private static readonly DateTimeOffset Ahora = DateTimeOffset.UtcNow;

    private sealed class EnvioFalso : IEnvioNotificaciones
    {
        public readonly ConcurrentQueue<(string Endpoint, string Carga)> Enviados = new();

        public Task<ResultadoPush> EnviarAsync(DestinoPush destino, string carga, CancellationToken cancelacion)
        {
            if (destino.Endpoint.EndsWith("falla")) throw new HttpRequestException("servicio caído");
            if (destino.Endpoint.EndsWith("caducada")) return Task.FromResult(ResultadoPush.Caducada);
            Enviados.Enqueue((destino.Endpoint, carga));
            return Task.FromResult(ResultadoPush.Enviado);
        }
    }

    private sealed class AvisoRoto : IAvisoCambioPedido
    {
        public void Avisar(AvisoPedido aviso) => throw new InvalidOperationException("aviso roto");
    }

    private static ContextoBlackHellHeim Nuevo(string cadena) => new(new DbContextOptionsBuilder<ContextoBlackHellHeim>().UseSqlServer(cadena).Options);

    private static Pedido NuevoPedido(Guid usuaria, (Guid Diseno, Guid Variante) linea) => Pedido.Crear(usuaria, Guid.NewGuid().ToString("N"), new string('a', 64),
        [new LineaNuevaPedido(linea.Diseno, linea.Variante, 1, 300m)], new EnvioPedido("STANDARD", "Estándar", 3, 7, 99m),
        new DomicilioPedido("Destinataria Secreta", "5555555555", "Calle Secreta 1", "CDMX", "CDMX", "01000"), Ahora);

    private static Usuario NuevaUsuaria(string n) =>
        new() { Id = Guid.NewGuid(), UserName = n, NormalizedUserName = n.ToUpperInvariant(), Email = n + "@blackhellheim.test" };

    private static (Diseno, ProductoBase) NuevoDiseno()
    {
        var producto = ProductoBase.Crear(71, "Playera", "T-SHIRT");
        var arte = ArchivoArte.Crear("https://a.test/a.png", "a.png", "image/png", 10, 4500, 5400, new string('a', 64), Ahora);
        var d = Diseno.Crear("Lobo", null, Ahora);
        d.AsignarArte(arte, Ahora);
        d.ReemplazarVariantes([Variante.Crear(producto, 7000, "Black", "#111111", "M", 10m)], Ahora);
        return (d, producto);
    }

    private static (Guid, Guid) Linea(Diseno d) => (d.Id, d.Variantes.First().Id);

    private async Task<(string Cadena, Guid Ana, Guid Eva)> PrepararAsync()
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = Nuevo(cadena);
        await c.Database.MigrateAsync();
        var (ana, eva) = (NuevaUsuaria("ana"), NuevaUsuaria("eva"));
        var (diseno, producto) = NuevoDiseno();
        c.AddRange(producto, diseno);
        c.Users.AddRange(ana, eva);
        await c.SaveChangesAsync();
        return (cadena, ana.Id, eva.Id);
    }

    private static async Task<Pedido> Sembrar(string cadena, Guid usuaria)
    {
        await using var c = Nuevo(cadena);
        var p = NuevoPedido(usuaria, Linea(await c.Disenos.Include(d => d.Variantes).SingleAsync()));
        c.Pedidos.Add(p);
        await c.SaveChangesAsync();
        return p;
    }

    private sealed record Servidor(IServiceProvider Services, Func<HttpClient> CreateClient, IAsyncDisposable Fabrica) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Fabrica.DisposeAsync();
    }

    private static Servidor Sitio(string cadena, bool push = false, Action<IServiceCollection>? servicios = null)
    {
        var (publica, privada) = ClavesPrueba.Vapid();
        var fabrica = FabricaApiPruebas.Con(cadena).WithWebHostBuilder(b =>
        {
            b.UseSetting("Salida:Activa", "false");
            if (push)
            {
                b.UseSetting("Notificaciones:PushActivo", "true");
                b.UseSetting("Notificaciones:Vapid:ClavePublica", publica);
                b.UseSetting("Notificaciones:Vapid:ClavePrivada", privada);
                b.UseSetting("Notificaciones:Vapid:Asunto", "mailto:pruebas@blackhellheim.test");
            }

            if (servicios is not null) b.ConfigureServices(servicios);
        });
        return new Servidor(fabrica.Services, fabrica.CreateClient, fabrica);
    }

    private static HttpClient Cliente(Servidor f, Guid? usuaria)
    {
        var c = f.CreateClient();
        if (usuaria is not { } id) return c;
        using var ambito = f.Services.CreateScope();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            ambito.ServiceProvider.GetRequiredService<IEmisorTokens>().CrearTokenAcceso(new UsuarioIdentidad(id, "u@blackhellheim.test", "Cliente")));
        return c;
    }

    private static async Task Cambiar(Servidor f, Guid pedido, Action<Pedido> cambio)
    {
        using var a = f.Services.CreateScope();
        var repo = a.ServiceProvider.GetRequiredService<IRepositorioPedidos>();
        var p = (await repo.ObtenerPorIdAsync(pedido, default))!;
        cambio(p);
        Assert.True(await repo.GuardarAsync(p, null, default));
    }

    private static async Task Hasta(Func<Task<bool>> condicion)
    {
        for (var i = 0; i < 200; i++)
        {
            if (await condicion()) return;
            await Task.Delay(50);
        }

        Assert.Fail("La condición nunca se cumplió.");
    }

    private Task<int> Contar(string cadena, string tabla, string donde = "1=1") => sql.ConsultarEscalarAsync<int>(cadena, $"SELECT COUNT(*) FROM dbo.{tabla} WHERE {donde}");

    private Task HastaHaber(string cadena, int n) => Hasta(async () => await Contar(cadena, "Notificaciones") >= n);

    private static async Task<JsonElement> Json(HttpClient c, string ruta) => JsonDocument.Parse(await c.GetStringAsync(ruta)).RootElement.Clone();

    private static object Alta(string endpoint) => new { endpoint, p256dh = ClavesPrueba.Vapid().Publica, auth = ClavesPrueba.Auth() };

    private static string Fcm(string n) => "https://fcm.googleapis.com/fcm/send/" + n;

    private static async Task Estado(HttpStatusCode esperado, Task<HttpResponseMessage> r) => Assert.Equal(esperado, (await r).StatusCode);

    private static Task<HttpResponseMessage> Baja(HttpClient c, string endpoint) =>
        c.SendAsync(new HttpRequestMessage(HttpMethod.Delete, Suscripcion) { Content = JsonContent.Create(new { endpoint }) });

    private static void Avisar(Servidor f, Guid usuaria, Guid pedido, EstadoPedido estado, DateTimeOffset cuando) =>
        f.Services.GetRequiredService<IAvisoCambioPedido>().Avisar(new AvisoPedido(usuaria, pedido, estado, cuando));

    [Fact]
    public async Task SinTokenTodasLasRutasDan401()
    {
        var (cadena, _, _) = await PrepararAsync();
        await using var f = Sitio(cadena, push: true);
        var c = Cliente(f, null);

        await Estado(HttpStatusCode.Unauthorized, c.GetAsync("/notificaciones"));
        await Estado(HttpStatusCode.Unauthorized, c.PostAsync($"/notificaciones/{Guid.NewGuid()}/leer", null));
        await Estado(HttpStatusCode.Unauthorized, c.PostAsync("/notificaciones/leer-todas", null));
        await Estado(HttpStatusCode.Unauthorized, c.GetAsync("/notificaciones/push/clave-publica"));
        await Estado(HttpStatusCode.Unauthorized, c.PostAsJsonAsync(Suscripcion, Alta(Fcm("a"))));
        await Estado(HttpStatusCode.Unauthorized, Baja(c, Fcm("a")));
    }

    [Fact]
    public async Task CadaCambioDeEstadoGeneraUnSoloAvisoAunqueSeRepita()
    {
        var (cadena, ana, _) = await PrepararAsync();
        var (uno, dos, tres) = (await Sembrar(cadena, ana), await Sembrar(cadena, ana), await Sembrar(cadena, ana));
        await using var f = Sitio(cadena);
        _ = f.CreateClient();

        await Cambiar(f, uno.Id, p => p.MarcarPagado(Ahora));
        await Cambiar(f, uno.Id, p => p.MarcarPagado(Ahora)); // sin cambio: no avisa
        await Cambiar(f, uno.Id, p => p.IniciarProduccion(Ahora));
        await Cambiar(f, uno.Id, p => p.Enviar(Ahora));
        await Cambiar(f, uno.Id, p => p.Entregar(Ahora));
        await Cambiar(f, dos.Id, p => p.Cancelar(Ahora));
        await Cambiar(f, tres.Id, p => p.MarcarPagado(Ahora));
        await Cambiar(f, tres.Id, p => p.Reembolsar(Ahora));
        Avisar(f, ana, uno.Id, EstadoPedido.Pagado, Ahora); // el mismo cambio entregado dos veces
        var testigo = await Sembrar(cadena, ana);
        await Cambiar(f, testigo.Id, p => p.Cancelar(Ahora)); // la cola es ordenada: cuando llega, lo anterior ya pasó
        await HastaHaber(cadena, 8);

        Assert.Equal(8, await Contar(cadena, "Notificaciones"));
        Assert.Equal(4, await Contar(cadena, "Notificaciones", $"PedidoId = '{uno.Id}'"));
        foreach (var tipo in Notificacion.Tipos) Assert.True(await Contar(cadena, "Notificaciones", $"Tipo = '{tipo}'") >= 1, tipo);
    }

    [Fact]
    public async Task RefrescarMontosNoAvisa()
    {
        var (cadena, ana, _) = await PrepararAsync();
        var (uno, testigo) = (await Sembrar(cadena, ana), await Sembrar(cadena, ana));
        await using var f = Sitio(cadena);
        _ = f.CreateClient();

        await Cambiar(f, uno.Id, p => p.Refrescar([.. p.Lineas.Select(l => new LineaNuevaPedido(l.DisenoId, l.VarianteId, l.Cantidad, 400m))],
            new EnvioPedido("STANDARD", "Estándar", 3, 7, 99m), Ahora));
        await Cambiar(f, testigo.Id, p => p.Cancelar(Ahora));
        await HastaHaber(cadena, 1);

        Assert.Equal(1, await Contar(cadena, "Notificaciones"));
    }

    [Fact]
    public async Task BandejaPaginadaAisladaYSinDatosPersonales()
    {
        var (cadena, ana, eva) = await PrepararAsync();
        await using var f = Sitio(cadena);
        var (deAna, deEva) = (Cliente(f, ana), Cliente(f, eva));
        var pedidos = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToList();
        for (var i = 0; i < pedidos.Count; i++) Avisar(f, ana, pedidos[i], EstadoPedido.Pagado, Ahora.AddMinutes(i));
        await HastaHaber(cadena, 25);

        var cruda = await deAna.GetStringAsync("/notificaciones");
        var primera = await Json(deAna, "/notificaciones");
        Assert.Equal(20, primera.GetProperty("tamano").GetInt32());
        Assert.Equal(20, primera.GetProperty("elementos").GetArrayLength());
        Assert.Equal(25, primera.GetProperty("total").GetInt32());
        Assert.Equal(25, primera.GetProperty("noLeidas").GetInt32());
        Assert.Equal(pedidos[24], primera.GetProperty("elementos")[0].GetProperty("pedidoId").GetGuid());
        Assert.Equal(7, primera.GetProperty("elementos")[0].EnumerateObject().Count());
        Assert.DoesNotContain(ana.ToString(), cruda);
        Assert.Equal(5, (await Json(deAna, "/notificaciones?pagina=2")).GetProperty("elementos").GetArrayLength());
        Assert.Equal(0, (await Json(deAna, "/notificaciones?pagina=2147483647&tamano=50")).GetProperty("elementos").GetArrayLength());
        foreach (var mala in new[] { "pagina=0", "tamano=0", "tamano=51" })
            await Estado(HttpStatusCode.BadRequest, deAna.GetAsync("/notificaciones?" + mala));

        var id = primera.GetProperty("elementos")[0].GetProperty("id").GetGuid();
        Assert.Equal(0, (await Json(deEva, "/notificaciones")).GetProperty("total").GetInt32());
        await Estado(HttpStatusCode.NotFound, deEva.PostAsync($"/notificaciones/{id}/leer", null));
        await Estado(HttpStatusCode.NoContent, deEva.PostAsync("/notificaciones/leer-todas", null));
        await Estado(HttpStatusCode.NotFound, deAna.PostAsync($"/notificaciones/{Guid.NewGuid()}/leer", null));
        Assert.Equal(25, (await Json(deAna, "/notificaciones")).GetProperty("noLeidas").GetInt32());

        await Estado(HttpStatusCode.NoContent, deAna.PostAsync($"/notificaciones/{id}/leer", null));
        var leida = (await Json(deAna, "/notificaciones")).GetProperty("elementos")[0].GetProperty("leidaUtc").GetString();
        await Estado(HttpStatusCode.NoContent, deAna.PostAsync($"/notificaciones/{id}/leer", null));
        var despues = await Json(deAna, "/notificaciones");
        Assert.Equal(leida, despues.GetProperty("elementos")[0].GetProperty("leidaUtc").GetString());
        Assert.Equal(24, despues.GetProperty("noLeidas").GetInt32());
        var pendientes = await Json(deAna, "/notificaciones?soloNoLeidas=true&tamano=50");
        Assert.Equal(24, pendientes.GetProperty("total").GetInt32());
        Assert.Equal(24, pendientes.GetProperty("elementos").GetArrayLength());

        await Estado(HttpStatusCode.NoContent, deAna.PostAsync("/notificaciones/leer-todas", null));
        Assert.Equal(0, (await Json(deAna, "/notificaciones")).GetProperty("noLeidas").GetInt32());
        Assert.Equal(leida, (await Json(deAna, "/notificaciones")).GetProperty("elementos")[0].GetProperty("leidaUtc").GetString());
    }

    public enum Averia { GanchoRoto, TablaAusente, TablaBloqueada }

    [Theory]
    [InlineData(Averia.GanchoRoto)]
    [InlineData(Averia.TablaAusente)]
    [InlineData(Averia.TablaBloqueada)]
    public async Task UnFalloAlNotificarNoImpideNiRetrasaElPagoPorWebhook(Averia averia)
    {
        var (cadena, ana, _) = await PrepararAsync();
        var pedido = await Sembrar(cadena, ana);
        var centavos = (long)(pedido.TotalMxn * 100);
        await using (var c = Nuevo(cadena))
        {
            c.IntentosPago.Add(IntentoPago.Crear(pedido.Id, "cs_1", "https://checkout.stripe.test/1", centavos, Ahora.AddHours(1), Ahora));
            await c.SaveChangesAsync();
            if (averia == Averia.TablaAusente) await c.Database.ExecuteSqlRawAsync("DROP TABLE dbo.Notificaciones");
        }

        await using var bloqueo = Nuevo(cadena);
        await using var transaccion = averia == Averia.TablaBloqueada ? await bloqueo.Database.BeginTransactionAsync() : null;
        if (transaccion is not null)
            await bloqueo.Database.ExecuteSqlRawAsync("SELECT TOP 1 1 FROM dbo.Notificaciones WITH (TABLOCKX, HOLDLOCK)");

        await using var f = Sitio(cadena, servicios: averia == Averia.GanchoRoto
            ? s => s.Replace(ServiceDescriptor.Singleton<IAvisoCambioPedido>(new AvisoRoto()))
            : null);
        _ = f.CreateClient();
        var cuerpo = JsonSerializer.Serialize(new
        {
            id = "evt_1", type = "checkout.session.completed",
            data = new { @object = new { id = "cs_1", payment_status = "paid", amount_total = centavos, currency = "mxn", payment_intent = "pi_1" } }
        });
        var cronometro = System.Diagnostics.Stopwatch.StartNew();
        using (var a = f.Services.CreateScope())
            Assert.True((await a.ServiceProvider.GetRequiredService<ISender>()
                .Send(new RecibirWebhookComando("stripe", "evt_1", "checkout.session.completed", cuerpo))).EsExito);

        Assert.True(cronometro.Elapsed < TimeSpan.FromSeconds(15), cronometro.Elapsed.ToString());
        Assert.Equal(1, await Contar(cadena, "Pedidos", "Estado = 'Pagado'"));
        Assert.Equal(1, await Contar(cadena, "EventosWebhook", "Estado = 'Procesado'"));
        Assert.Equal(1, await Contar(cadena, "MensajesSalida", "Tipo = 'pedido.pagado'"));
        if (transaccion is not null)
        {
            await transaccion.RollbackAsync();
            await HastaHaber(cadena, 1); // al liberarse, el aviso pendiente se escribe
        }
    }

    [Fact]
    public async Task LasSuscripcionesSonIdempotentesConMaximoCincoYSoloPropias()
    {
        var (cadena, ana, eva) = await PrepararAsync();
        await using var f = Sitio(cadena);
        var (deAna, deEva) = (Cliente(f, ana), Cliente(f, eva));
        Task<int> De(Guid u) => Contar(cadena, "SuscripcionesPush", $"UsuarioId = '{u}'");

        await Estado(HttpStatusCode.NoContent, deAna.PostAsJsonAsync(Suscripcion, Alta(Fcm("0"))));
        await Estado(HttpStatusCode.NoContent, deAna.PostAsJsonAsync(Suscripcion, Alta(Fcm("0"))));
        Assert.Equal(1, await De(ana));
        for (var i = 1; i <= 5; i++) await Estado(HttpStatusCode.NoContent, deAna.PostAsJsonAsync(Suscripcion, Alta(Fcm($"{i}"))));
        Assert.Equal(5, await De(ana));
        Assert.Equal(0, await Contar(cadena, "SuscripcionesPush", $"Endpoint = '{Fcm("0")}'")); // sale la más antigua

        await Estado(HttpStatusCode.NoContent, Baja(deEva, Fcm("5"))); // ajena: no la quita
        Assert.Equal(5, await De(ana));
        await Estado(HttpStatusCode.NoContent, deEva.PostAsJsonAsync(Suscripcion, Alta(Fcm("5")))); // mismo navegador, otra cuenta
        Assert.Equal((4, 1), (await De(ana), await De(eva)));
        await Estado(HttpStatusCode.NoContent, Baja(deEva, Fcm("5")));
        await Estado(HttpStatusCode.NoContent, Baja(deEva, Fcm("5")));
        Assert.Equal(0, await De(eva));

        var buena = ClavesPrueba.Vapid().Publica;
        foreach (var mala in new object[]
        {
            new { }, Alta("https://127.0.0.1/x"), Alta(Fcm(new string('x', 1000))),
            new { endpoint = Fcm("m"), p256dh = "corta", auth = ClavesPrueba.Auth() },
            new { endpoint = Fcm("m"), p256dh = buena, auth = "###" }
        })
        {
            var r = await deAna.PostAsJsonAsync(Suscripcion, mala);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        }

        await Estado(HttpStatusCode.BadRequest, Baja(deAna, ""));
        Assert.Equal(4, await De(ana));
    }

    [Fact]
    public async Task LasAltasSimultaneasNiFallanNiDuplicanNiRebasanElMaximo()
    {
        var (cadena, ana, eva) = await PrepararAsync();
        await using var f = Sitio(cadena);
        var (deAna, deEva) = (Cliente(f, ana), Cliente(f, eva));

        var misma = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => (i % 2 == 0 ? deAna : deEva).PostAsJsonAsync(Suscripcion, Alta(Fcm("compartida")))));
        Assert.Equal(1, await Contar(cadena, "SuscripcionesPush", $"Endpoint = '{Fcm("compartida")}'"));
        var distintas = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => deAna.PostAsJsonAsync(Suscripcion, Alta(Fcm($"d{i}")))));

        Assert.All(misma.Concat(distintas), r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        Assert.Equal(5, await Contar(cadena, "SuscripcionesPush", $"UsuarioId = '{ana}'"));
    }

    [Fact]
    public async Task ConPushApagadoNadaFalla()
    {
        var (cadena, ana, _) = await PrepararAsync();
        var pedido = await Sembrar(cadena, ana);
        var envio = new EnvioFalso();
        await using var f = Sitio(cadena, servicios: s => s.Replace(ServiceDescriptor.Singleton<IEnvioNotificaciones>(envio)));
        var c = Cliente(f, ana);

        await Estado(HttpStatusCode.NotFound, c.GetAsync("/notificaciones/push/clave-publica"));
        await Estado(HttpStatusCode.NoContent, c.PostAsJsonAsync(Suscripcion, Alta(Fcm("a"))));
        await Cambiar(f, pedido.Id, p => p.MarcarPagado(Ahora));
        await HastaHaber(cadena, 1);
        await f.DisposeAsync(); // el apagado drena la cola

        Assert.Empty(envio.Enviados);
    }

    [Fact]
    public async Task ConPushActivoEnviaBorraLasCaducadasYUnFalloNoAfecta()
    {
        var (cadena, ana, eva) = await PrepararAsync();
        var pedido = await Sembrar(cadena, ana);
        var envio = new EnvioFalso();
        await using var f = Sitio(cadena, push: true, s => s.Replace(ServiceDescriptor.Singleton<IEnvioNotificaciones>(envio)));
        var c = Cliente(f, ana);
        Assert.NotEmpty((await Json(c, "/notificaciones/push/clave-publica")).GetProperty("clavePublica").GetString()!);
        foreach (var n in new[] { "falla", "caducada", "buena" }) await Estado(HttpStatusCode.NoContent, c.PostAsJsonAsync(Suscripcion, Alta(Fcm(n))));
        await Estado(HttpStatusCode.NoContent, Cliente(f, eva).PostAsJsonAsync(Suscripcion, Alta(Fcm("de-eva"))));

        await Cambiar(f, pedido.Id, p => p.MarcarPagado(Ahora));
        await Hasta(async () => await Contar(cadena, "SuscripcionesPush") == 3 && !envio.Enviados.IsEmpty);
        Avisar(f, ana, pedido.Id, EstadoPedido.Pagado, Ahora); // repetido: ni aviso ni push
        await Cambiar(f, pedido.Id, p => p.IniciarProduccion(Ahora));
        await Hasta(() => Task.FromResult(envio.Enviados.Count >= 2));

        Assert.Equal(2, envio.Enviados.Count);
        Assert.All(envio.Enviados, e => Assert.Equal(Fcm("buena"), e.Endpoint));
        Assert.DoesNotContain("Secreta", string.Concat(envio.Enviados.Select(e => e.Carga)));
        Assert.Equal(0, await Contar(cadena, "SuscripcionesPush", $"Endpoint = '{Fcm("caducada")}'"));
        Assert.Equal(2, await Contar(cadena, "Notificaciones"));
    }

    [Fact]
    public async Task LaMigracionEsAditivaSeRevierteConDatosYBorrarLaUsuariaArrastraLoSuyo()
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = Nuevo(cadena);
        var migrador = c.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrador.MigrateAsync("AgregarResenas");
        var (conPedido, sinPedido) = (NuevaUsuaria("ana"), NuevaUsuaria("eva"));
        var (diseno, producto) = NuevoDiseno();
        c.AddRange(producto, diseno);
        c.Users.AddRange(conPedido, sinPedido);
        await c.SaveChangesAsync();
        c.Pedidos.Add(NuevoPedido(conPedido.Id, Linea(diseno)));
        await c.SaveChangesAsync();

        await migrador.MigrateAsync();
        await c.Database.ExecuteSqlAsync($"INSERT dbo.Notificaciones (Id, UsuarioId, Tipo, Titulo, Texto, CreadaUtc) VALUES (NEWID(), {sinPedido.Id}, 'Pagado', 't', 'x', SYSUTCDATETIME())");
        await c.Database.ExecuteSqlAsync($"INSERT dbo.SuscripcionesPush (Id, UsuarioId, Endpoint, EndpointHash, P256dh, Auth, ActualizadaUtc) VALUES (NEWID(), {sinPedido.Id}, 'e', {new string('a', 64)}, 'p', 'a', SYSUTCDATETIME())");
        await c.Database.ExecuteSqlAsync($"DELETE dbo.AspNetUsers WHERE Id = {sinPedido.Id}");

        Assert.Equal((0, 0), (await Contar(cadena, "Notificaciones"), await Contar(cadena, "SuscripcionesPush")));
        await migrador.MigrateAsync("AgregarResenas");
        Assert.Equal(1, await Contar(cadena, "Pedidos"));
        Assert.Equal(1, await Contar(cadena, "AspNetUsers"));
        Assert.Null(await sql.ConsultarEscalarAsync<string>(cadena, "SELECT OBJECT_ID('dbo.Notificaciones')"));
        await migrador.MigrateAsync(); // y vuelve a aplicarse
    }
}
