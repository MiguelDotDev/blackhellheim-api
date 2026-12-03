using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Infraestructura.Identidad;
using BlackHellHeim.Infraestructura.Persistencia;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Dobles;
using BlackHellHeim.Pruebas.Infraestructura.Persistencia;
using BlackHellHeim.Pruebas.Precios;
using Mediator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>T011: pedidos contra SQL Server real (CE-001, outbox transaccional, FK compuesta, aislamiento entre dos usuarias).</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class PedidosSqlServerPruebas(ContenedorSqlServer sql)
{
    private static readonly DateTimeOffset Ahora = DateTimeOffset.UtcNow;

    private sealed record Escenario(string Cadena, Guid Ana, Guid Beto, Diseno Calavera, Diseno Lobo, Variante Compartida, Variante SoloLobo);

    private static ContextoBlackHellHeim Nuevo(string cadena) => new(new DbContextOptionsBuilder<ContextoBlackHellHeim>().UseSqlServer(cadena).Options);

    private static Diseno NuevoDiseno(string nombre, params Variante[] variantes)
    {
        var arte = ArchivoArte.Crear($"https://a.test/{Guid.NewGuid():N}.png", $"{Guid.NewGuid():N}.png", "image/png", 10, 4500, 5400,
            Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), Ahora);
        var d = Diseno.Crear(nombre, null, Ahora);
        d.AsignarArte(arte, Ahora);
        d.ReemplazarVariantes(variantes, Ahora);
        d.CambiarEstado(EstadoDiseno.Publicado, Ahora);
        return d;
    }

    private async Task<Escenario> PrepararAsync()
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = Nuevo(cadena);
        await c.Database.MigrateAsync();
        var producto = ProductoBase.Crear(71, "Playera", "T-SHIRT");
        var compartida = Variante.Crear(producto, 7001, "Black", "#111111", "M", 10m);
        var soloLobo = Variante.Crear(producto, 7002, "Black", "#111111", "L", 14m);
        var calavera = NuevoDiseno("Calavera", compartida);
        var lobo = NuevoDiseno("Lobo", compartida, soloLobo);
        var ana = new Usuario { Id = Guid.NewGuid(), UserName = "ana", NormalizedUserName = "ANA", Email = "ana@blackhellheim.test" };
        var beto = new Usuario { Id = Guid.NewGuid(), UserName = "beto", NormalizedUserName = "BETO", Email = "beto@blackhellheim.test" };
        c.ProductosBase.Add(producto);
        c.Disenos.AddRange(calavera, lobo);
        c.Users.AddRange(ana, beto);
        await c.SaveChangesAsync();
        return new Escenario(cadena, ana.Id, beto.Id, calavera, lobo, compartida, soloLobo);
    }

    private static (IAsyncDisposable F, Func<Guid, HttpClient> Cliente, Func<IServiceScope> Ambito) Sitio(Escenario e)
    {
        var tipoCambio = new ProveedorTipoCambioFalso { Tasa = new TasaProveedor(ServicioTipoCambio.Hoy(TimeProvider.System), 18m) };
        var f = FabricaApiPruebas.Con(e.Cadena).WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.Replace(ServiceDescriptor.Singleton<IProveedorTipoCambio>(tipoCambio));
            s.Replace(ServiceDescriptor.Singleton<IProveedorImpresion>(new ProveedorEnviosFalso()));
        }));
        HttpClient Cliente(Guid usuaria)
        {
            var c = f.CreateClient();
            using var ambito = f.Services.CreateScope();
            var token = ambito.ServiceProvider.GetRequiredService<IEmisorTokens>().CrearTokenAcceso(new UsuarioIdentidad(usuaria, "u@blackhellheim.test", "Cliente"));
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return c;
        }

        return (f, Cliente, f.Services.CreateScope);
    }

    private static object Cuerpo(Escenario e, int cantidad = 2) => new
    {
        domicilio = new { destinatario = "Ana", telefono = "5512345678", calle = "Calle 1", ciudad = "CDMX", estado = "CDMX", codigoPostal = "06600" },
        lineas = new[] { new { disenoSlug = "calavera", varianteId = e.Compartida.Id, cantidad }, new { disenoSlug = "lobo", varianteId = e.Compartida.Id, cantidad = 1 } },
        metodoEnvioId = "STANDARD"
    };

    private static Task<HttpResponseMessage> Post(HttpClient c, object cuerpo, string clave)
    {
        var m = new HttpRequestMessage(HttpMethod.Post, "/pedidos") { Content = JsonContent.Create(cuerpo) };
        m.Headers.Add("Idempotency-Key", clave);
        return c.SendAsync(m);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private Task<int> Contar(string cadena, string tabla, string donde = "1=1") => sql.ConsultarEscalarAsync<int>(cadena, $"SELECT COUNT(*) FROM dbo.{tabla} WHERE {donde}");

    [Fact]
    public async Task VeinteCreacionesSimultaneasConLaMismaClaveProducenUnPedidoYUnMensaje()
    {
        var e = await PrepararAsync();
        var (f, cliente, _) = Sitio(e);
        await using var _ = f;
        var c = cliente(e.Ana);

        var respuestas = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Post(c, Cuerpo(e), "k-carrera"))));

        Assert.Equal(1, respuestas.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(19, respuestas.Count(r => r.StatusCode == HttpStatusCode.OK));
        var ids = (await Task.WhenAll(respuestas.Select(Json))).Select(j => j.GetProperty("id").GetGuid()).Distinct().ToList();
        Assert.Single(ids);
        Assert.Equal(1, await Contar(e.Cadena, "Pedidos"));
        Assert.Equal(2, await Contar(e.Cadena, "LineasPedido")); // mismo varianteId en dos diseños = dos líneas
        Assert.Equal(1, await Contar(e.Cadena, "MensajesSalida", "Tipo = 'pedido.creado'"));
    }

    [Fact]
    public async Task ElPedidoGuardaDisenoYVarianteLaFotografiaDelPrecioYElEstadoDelDomicilio()
    {
        var e = await PrepararAsync();
        var (f, cliente, _) = Sitio(e);
        await using var _ = f;

        var r = await Post(cliente(e.Ana), Cuerpo(e), "k1");

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var j = await Json(r);
        Assert.Equal(3 * j.GetProperty("lineas")[0].GetProperty("precioUnitarioMxn").GetDecimal(), j.GetProperty("subtotalMxn").GetDecimal());
        Assert.Equal(2, await Contar(e.Cadena, "LineasPedido", $"VarianteId = '{e.Compartida.Id}' AND PrecioUnitarioMxn > 0"));
        Assert.Equal(1, await Contar(e.Cadena, "LineasPedido", $"DisenoId = '{e.Calavera.Id}'"));
        Assert.Equal(1, await Contar(e.Cadena, "LineasPedido", $"DisenoId = '{e.Lobo.Id}'"));
        Assert.Equal("CDMX", await sql.ConsultarEscalarAsync<string>(e.Cadena, "SELECT EstadoDomicilio FROM dbo.Pedidos"));
        Assert.Equal("PendientePago", await sql.ConsultarEscalarAsync<string>(e.Cadena, "SELECT Estado FROM dbo.Pedidos"));
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.Pedidos WHERE TotalMxn = SubtotalMxn + EnvioMxn"));
    }

    [Fact]
    public async Task DosUsuariasNoVenNiMezclanSusPedidosNiSusClaves()
    {
        var e = await PrepararAsync();
        var (f, cliente, _) = Sitio(e);
        await using var _ = f;
        var ana = cliente(e.Ana);
        var beto = cliente(e.Beto);
        var idAna = (await Json(await Post(ana, Cuerpo(e), "misma-clave"))).GetProperty("id").GetGuid();

        var verBeto = await beto.GetAsync($"/pedidos/{idAna}");
        var crearBeto = await Post(beto, Cuerpo(e, cantidad: 3), "misma-clave");

        Assert.Equal(HttpStatusCode.NotFound, verBeto.StatusCode);
        Assert.Equal(HttpStatusCode.Created, crearBeto.StatusCode); // la clave es por usuaria: no choca con la de Ana
        var idBeto = (await Json(crearBeto)).GetProperty("id").GetGuid();
        Assert.NotEqual(idAna, idBeto);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/pedidos/{idBeto}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/pedidos/{idAna}")).StatusCode);
        Assert.Equal(1, await Contar(e.Cadena, "Pedidos", $"UsuarioId = '{e.Ana}'"));
        Assert.Equal(1, await Contar(e.Cadena, "Pedidos", $"UsuarioId = '{e.Beto}'"));
    }

    [Fact]
    public async Task CrearVaciaSoloElCarritoDeQuienCreaYSoloLaPrimeraVez()
    {
        var e = await PrepararAsync();
        var (f, cliente, _) = Sitio(e);
        await using var _ = f;
        var ana = cliente(e.Ana);
        var beto = cliente(e.Beto);
        foreach (var u in new[] { ana, beto })
            Assert.Equal(HttpStatusCode.OK, (await u.PutAsJsonAsync($"/carrito/lineas/calavera/{e.Compartida.Id}", new { cantidad = 1 })).StatusCode);

        await Post(ana, Cuerpo(e), "k1");

        Assert.Equal(0, await Contar(e.Cadena, "LineasCarrito", $"CarritoId IN (SELECT Id FROM dbo.Carritos WHERE UsuarioId = '{e.Ana}')"));
        Assert.Equal(1, await Contar(e.Cadena, "LineasCarrito", $"CarritoId IN (SELECT Id FROM dbo.Carritos WHERE UsuarioId = '{e.Beto}')"));
        await ana.PutAsJsonAsync($"/carrito/lineas/calavera/{e.Compartida.Id}", new { cantidad = 1 });
        Assert.Equal(HttpStatusCode.OK, (await Post(ana, Cuerpo(e), "k1")).StatusCode);
        Assert.Equal(1, await Contar(e.Cadena, "LineasCarrito", $"CarritoId IN (SELECT Id FROM dbo.Carritos WHERE UsuarioId = '{e.Ana}')"));
    }

    [Fact]
    public async Task CrearYPagarEscribenSuMensajeYPagarDiezVecesEscribeUnoSolo()
    {
        var e = await PrepararAsync();
        var (f, cliente, ambito) = Sitio(e);
        await using var _ = f;
        var id = (await Json(await Post(cliente(e.Ana), Cuerpo(e), "k1"))).GetProperty("id").GetGuid();

        var centavos = await sql.ConsultarEscalarAsync<long>(e.Cadena, "SELECT CAST(TotalMxn * 100 AS bigint) FROM dbo.Pedidos");

        var resultados = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(async () =>
        {
            using var a = ambito();
            return await a.ServiceProvider.GetRequiredService<ISender>().Send(new MarcarPedidoPagadoComando(id, centavos));
        })));

        Assert.All(resultados, r => Assert.Equal("Pagado", r.Valor!.Pedido.Estado));
        Assert.Equal(1, await Contar(e.Cadena, "MensajesSalida", "Tipo = 'pedido.creado'"));
        Assert.Equal(1, await Contar(e.Cadena, "MensajesSalida", "Tipo = 'pedido.pagado'"));
        Assert.Equal(1, await Contar(e.Cadena, "Pedidos", "Estado = 'Pagado' AND PagadoUtc IS NOT NULL"));
    }

    [Fact]
    public async Task UnFalloAlEscribirElMensajeNoDejaPedidoNiLineasHuerfanos()
    {
        var e = await PrepararAsync();
        await using (var conexion = new SqlConnection(e.Cadena))
        {
            await conexion.OpenAsync();
            await using var cmd = conexion.CreateCommand();
            cmd.CommandText = "CREATE TRIGGER dbo.TR_Falla ON dbo.MensajesSalida INSTEAD OF INSERT AS THROW 50001, 'fallo simulado', 1;";
            await cmd.ExecuteNonQueryAsync();
        }

        var (f, cliente, _) = Sitio(e);
        await using var _ = f;

        var r = await Post(cliente(e.Ana), Cuerpo(e), "k1");

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        Assert.Equal(0, await Contar(e.Cadena, "Pedidos"));
        Assert.Equal(0, await Contar(e.Cadena, "LineasPedido"));
        Assert.Equal(0, await Contar(e.Cadena, "MensajesSalida"));
    }

    [Fact]
    public async Task LaBaseImpideParejasInexistentesCantidadesFueraDeRangoYTotalesIncoherentes()
    {
        var e = await PrepararAsync();
        var (f, cliente, _) = Sitio(e);
        await using var _ = f;
        var id = (await Json(await Post(cliente(e.Ana), Cuerpo(e), "k1"))).GetProperty("id").GetGuid();

        // SoloLobo no pertenece a Calavera: la FK compuesta a DisenosVariantes lo impide.
        var fk = await Assert.ThrowsAsync<SqlException>(() => Ejecutar(e.Cadena,
            "INSERT dbo.LineasPedido (Id, PedidoId, DisenoId, VarianteId, Cantidad, PrecioUnitarioMxn) VALUES (NEWID(), @p, @d, @v, 1, 10)",
            new SqlParameter("@p", id), new SqlParameter("@d", e.Calavera.Id), new SqlParameter("@v", e.SoloLobo.Id)));
        Assert.Equal(547, fk.Number);

        var cantidad = await Assert.ThrowsAsync<SqlException>(() => Ejecutar(e.Cadena,
            "INSERT dbo.LineasPedido (Id, PedidoId, DisenoId, VarianteId, Cantidad, PrecioUnitarioMxn) VALUES (NEWID(), @p, @d, @v, 11, 10)",
            new SqlParameter("@p", id), new SqlParameter("@d", e.Lobo.Id), new SqlParameter("@v", e.SoloLobo.Id)));
        Assert.Equal(547, cantidad.Number);

        var total = await Assert.ThrowsAsync<SqlException>(() => Ejecutar(e.Cadena, "UPDATE dbo.Pedidos SET TotalMxn = TotalMxn + 1"));
        Assert.Equal(547, total.Number);

        var duplicada = await Assert.ThrowsAsync<SqlException>(() => Ejecutar(e.Cadena,
            "INSERT dbo.LineasPedido (Id, PedidoId, DisenoId, VarianteId, Cantidad, PrecioUnitarioMxn) VALUES (NEWID(), @p, @d, @v, 1, 10)",
            new SqlParameter("@p", id), new SqlParameter("@d", e.Calavera.Id), new SqlParameter("@v", e.Compartida.Id)));
        Assert.Contains(duplicada.Number, new[] { 2601, 2627 });
    }

    [Fact]
    public async Task ElHistorialContraSqlServerAislaOrdenaPaginaYElDetalleTraeElCatalogo()
    {
        var e = await PrepararAsync();
        var (f, cliente, ambito) = Sitio(e);
        await using var _ = f;
        var ana = cliente(e.Ana);
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++) ids.Add((await Json(await Post(ana, Cuerpo(e), $"k{i}"))).GetProperty("id").GetGuid());
        await Post(cliente(e.Beto), Cuerpo(e), "k-beto");
        // El primero creado pasa a ser el más reciente: el orden sale de CreadoUtc, no de la inserción.
        await Ejecutar(e.Cadena, "UPDATE dbo.Pedidos SET CreadoUtc = DATEADD(day, 1, CreadoUtc) WHERE Id = @id", new SqlParameter("@id", ids[0]));
        var centavos = await sql.ConsultarEscalarAsync<long>(e.Cadena, $"SELECT CAST(TotalMxn * 100 AS bigint) FROM dbo.Pedidos WHERE Id = '{ids[0]}'");
        using (var a = ambito()) await a.ServiceProvider.GetRequiredService<ISender>().Send(new MarcarPedidoPagadoComando(ids[0], centavos));

        var primera = await Json(await ana.GetAsync("/pedidos?tamano=2"));
        var segunda = await Json(await ana.GetAsync("/pedidos?tamano=2&pagina=2"));
        var fuera = await Json(await ana.GetAsync($"/pedidos?tamano=50&pagina={int.MaxValue}"));
        var detalle = await Json(await ana.GetAsync($"/pedidos/{ids[0]}"));

        static IEnumerable<Guid> Ids(JsonElement j) => j.GetProperty("elementos").EnumerateArray().Select(x => x.GetProperty("id").GetGuid());
        Assert.Equal([ids[0], ids[2]], Ids(primera));
        Assert.Equal([ids[1]], Ids(segunda));
        Assert.Empty(Ids(fuera));
        Assert.Equal(3, primera.GetProperty("total").GetInt32());
        var resumen = primera.GetProperty("elementos")[0];
        Assert.Equal((2, 3, "Pagado"), (resumen.GetProperty("lineas").GetInt32(), resumen.GetProperty("piezas").GetInt32(), resumen.GetProperty("estado").GetString()));
        Assert.Equal(["Calavera", "Lobo"], detalle.GetProperty("lineas").EnumerateArray().Select(l => l.GetProperty("disenoNombre").GetString()!).Order());
        Assert.Equal("M", detalle.GetProperty("lineas")[0].GetProperty("talla").GetString());
        Assert.NotEqual(JsonValueKind.Null, detalle.GetProperty("pagadoUtc").ValueKind);
    }

    private static async Task Ejecutar(string cadena, string texto, params SqlParameter[] ps)
    {
        await using var conexion = new SqlConnection(cadena);
        await conexion.OpenAsync();
        await using var cmd = conexion.CreateCommand();
        cmd.CommandText = texto;
        cmd.Parameters.AddRange(ps);
        await cmd.ExecuteNonQueryAsync();
    }
}
