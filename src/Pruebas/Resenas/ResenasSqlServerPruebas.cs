using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Identidad;
using BlackHellHeim.Infraestructura.Persistencia;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Resenas;

/// <summary>HU-37: reseñas de extremo a extremo contra SQL Server real.</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class ResenasSqlServerPruebas(ContenedorSqlServer sql)
{
    private const string Ruta = "/catalogo/playeras/lobo/resenas";
    private static readonly DateTimeOffset Ahora = DateTimeOffset.UtcNow;

    private static ContextoBlackHellHeim Nuevo(string cadena) => new(new DbContextOptionsBuilder<ContextoBlackHellHeim>().UseSqlServer(cadena).Options);

    private static Diseno NuevoDiseno(ProductoBase producto)
    {
        var arte = ArchivoArte.Crear($"https://a.test/{Guid.NewGuid():N}.png", $"{Guid.NewGuid():N}.png", "image/png", 10, 4500, 5400,
            Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), Ahora);
        var d = Diseno.Crear("Lobo", null, Ahora);
        d.AsignarArte(arte, Ahora);
        d.ReemplazarVariantes([Variante.Crear(producto, 7000, "Black", "#111111", "M", 10m)], Ahora);
        d.CambiarEstado(EstadoDiseno.Publicado, Ahora);
        return d;
    }

    private static Usuario NuevaUsuaria(string n) =>
        new() { Id = Guid.NewGuid(), UserName = n, NormalizedUserName = n.ToUpperInvariant(), Email = n + "@blackhellheim.test" };

    private static Pedido NuevoPedido(Guid usuaria, Diseno d) => Pedido.Crear(usuaria, Guid.NewGuid().ToString("N"), new string('a', 64),
        [new LineaNuevaPedido(d.Id, d.Variantes.First().Id, 1, 300m)], new EnvioPedido("STANDARD", "Estándar", 3, 7, 99m),
        new DomicilioPedido("Destinataria Secreta", "5555555555", "Calle 1", "CDMX", "CDMX", "01000"), Ahora);

    /// <summary>Base con el diseño «lobo» y <paramref name="n"/> usuarias con un pedido en <paramref name="estado"/>.</summary>
    private async Task<(string Cadena, Guid[] Usuarias)> PrepararAsync(int n = 2, EstadoPedido estado = EstadoPedido.Pagado)
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = Nuevo(cadena);
        await c.Database.MigrateAsync();
        var producto = ProductoBase.Crear(71, "Playera", "T-SHIRT");
        var diseno = NuevoDiseno(producto);
        var usuarias = Enumerable.Range(0, n).Select(i => NuevaUsuaria($"usuaria{i}")).ToList();
        c.AddRange(producto, diseno);
        c.Users.AddRange(usuarias);
        await c.SaveChangesAsync();
        c.Pedidos.AddRange(usuarias.Select(u => NuevoPedido(u.Id, diseno)));
        await c.SaveChangesAsync();
        await Sql(cadena, $"UPDATE dbo.Pedidos SET Estado = '{estado}'");
        return (cadena, usuarias.Select(u => u.Id).ToArray());
    }

    private static (IAsyncDisposable F, Func<Guid?, string, HttpClient> Cliente) Sitio(string cadena)
    {
        var f = FabricaApiPruebas.Con(cadena);
        return (f, (usuaria, rol) =>
        {
            var c = f.CreateClient();
            if (usuaria is { } id)
            {
                using var ambito = f.Services.CreateScope();
                c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                    ambito.ServiceProvider.GetRequiredService<IEmisorTokens>().CrearTokenAcceso(new UsuarioIdentidad(id, "u@blackhellheim.test", rol)));
            }

            return c;
        }
        );
    }

    private static async Task<JsonElement> Json(HttpClient c, string ruta) =>
        JsonDocument.Parse(await c.GetStringAsync(ruta)).RootElement.Clone();

    private static async Task<JsonElement> Cuerpo(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static Task<HttpResponseMessage> Poner(HttpClient c, object estrellas, string? comentario = null, string? alias = null) =>
        c.PutAsJsonAsync(Ruta + "/mia", new { estrellas, comentario, alias });

    private static async Task Ok(Task<HttpResponseMessage> r) => Assert.Equal(HttpStatusCode.NoContent, (await r).StatusCode);

    private Task<int> Contar(string cadena) => sql.ConsultarEscalarAsync<int>(cadena, "SELECT COUNT(*) FROM dbo.Resenas")!;

    private static async Task Sql(string cadena, string texto)
    {
        await using var c = Nuevo(cadena);
        await c.Database.ExecuteSqlRawAsync(texto);
    }

    [Fact]
    public async Task SinSesionEscribirDa401YLaListaEsPublica()
    {
        var (cadena, _) = await PrepararAsync();
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(null, "");

        Assert.Equal(HttpStatusCode.Unauthorized, (await Poner(c, 5)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync(Ruta + "/mia")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.DeleteAsync(Ruta + "/mia")).StatusCode);
        var lista = await Json(c, Ruta);
        Assert.Equal(0, lista.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, lista.GetProperty("resumen").GetProperty("promedio").ValueKind);
        Assert.Equal(5, lista.GetProperty("resumen").GetProperty("distribucion").GetArrayLength());
        Assert.Equal(0, await Contar(cadena));
    }

    [Theory]
    [InlineData(EstadoPedido.Pagado, HttpStatusCode.NoContent)]
    [InlineData(EstadoPedido.EnProduccion, HttpStatusCode.NoContent)]
    [InlineData(EstadoPedido.Enviado, HttpStatusCode.NoContent)]
    [InlineData(EstadoPedido.Entregado, HttpStatusCode.NoContent)]
    [InlineData(EstadoPedido.PendientePago, HttpStatusCode.Forbidden)]
    [InlineData(EstadoPedido.Cancelado, HttpStatusCode.Forbidden)]
    [InlineData(EstadoPedido.Reembolsado, HttpStatusCode.Forbidden)]
    public async Task SoloReseñaQuienComproSegunElEstadoDelPedido(EstadoPedido estado, HttpStatusCode esperado)
    {
        var (cadena, u) = await PrepararAsync(1, estado);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;

        var r = await Poner(cliente(u[0], "Cliente"), 4);

        Assert.Equal(esperado, r.StatusCode);
        if (esperado != HttpStatusCode.Forbidden) return;
        var problema = await Cuerpo(r);
        Assert.Equal("compra_requerida", problema.GetProperty("codigo").GetString());
        Assert.Contains("comprado", problema.GetProperty("detail").GetString());
        Assert.Equal(0, await Contar(cadena));
    }

    [Fact]
    public async Task ElPedidoDeOtraUsuariaNoCuentaComoCompra()
    {
        var (cadena, u) = await PrepararAsync(2);
        await Sql(cadena, $"DELETE dbo.Pedidos WHERE UsuarioId = '{u[1]}'");
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;

        Assert.Equal(HttpStatusCode.Forbidden, (await Poner(cliente(u[1], "Cliente"), 4)).StatusCode);
    }

    [Theory]
    [InlineData("{\"estrellas\":0}")]
    [InlineData("{\"estrellas\":6}")]
    [InlineData("{\"estrellas\":4.5}")]
    [InlineData("{\"estrellas\":\"4\"}")]
    [InlineData("{}")]
    [InlineData("{\"estrellas\":4,\"comentario\":\"LARGO\"}")]
    [InlineData("{\"estrellas\":4,\"alias\":\"ana@correo.test\"}")]
    [InlineData("{\"estrellas\":4,\"alias\":\"12345678901234567890123456789012345678901\"}")]
    public async Task EntradaInvalidaDa400ConProblemDetails(string json)
    {
        var (cadena, u) = await PrepararAsync(1);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;

        var r = await cliente(u[0], "Cliente").PutAsync(Ruta + "/mia",
            new StringContent(json.Replace("LARGO", new string('x', 1001)), Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        // Un tipo JSON equivocado lo rechaza el enlazador de toda la API con un 400 sin cuerpo.
        if (!json.Contains("4.5") && !json.Contains("\"4\""))
            Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        Assert.Equal(0, await Contar(cadena));
    }

    [Fact]
    public async Task GuardaRecortadoSinInterpretarReemplazaYNuncaMuestraCorreoNiIds()
    {
        var (cadena, u) = await PrepararAsync(1);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(u[0], "Cliente");
        var maximo = new string('x', 1000);

        await Ok(Poner(c, 2, "  " + maximo + "  "));
        Assert.Equal(maximo, (await Json(c, Ruta + "/mia")).GetProperty("comentario").GetString());
        await Ok(Poner(c, 5, " <b>genial</b>\n ✨ ", "  Ana "));
        var mia = await Json(c, Ruta + "/mia");
        var cruda = await c.GetStringAsync(Ruta);
        var elemento = (await Json(c, Ruta)).GetProperty("elementos")[0];

        Assert.Equal(1, await Contar(cadena));
        Assert.Equal("<b>genial</b>\n ✨", mia.GetProperty("comentario").GetString());
        Assert.Equal("Ana", mia.GetProperty("alias").GetString());
        Assert.False(mia.GetProperty("oculta").GetBoolean());
        Assert.Equal("Ana", elemento.GetProperty("autora").GetString());
        Assert.Equal(5, elemento.EnumerateObject().Count());
        Assert.DoesNotContain("@", cruda);
        Assert.DoesNotContain("Destinataria", cruda);
        Assert.DoesNotContain(u[0].ToString(), cruda);

        await Ok(Poner(c, 3, "   ", " "));
        elemento = (await Json(c, Ruta)).GetProperty("elementos")[0];
        Assert.Equal("Compradora verificada", elemento.GetProperty("autora").GetString());
        Assert.Equal(JsonValueKind.Null, elemento.GetProperty("comentario").ValueKind);
    }

    [Fact]
    public async Task ResumenYPaginacionConVariasResenas()
    {
        var (cadena, u) = await PrepararAsync(4);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        int[] estrellas = [5, 4, 4, 1];
        for (var i = 0; i < 4; i++) await Ok(Poner(cliente(u[i], "Cliente"), estrellas[i], $"n{i}"));

        var pagina = await Json(cliente(null, ""), Ruta + "?pagina=2&tamano=3");
        var resumen = pagina.GetProperty("resumen");

        Assert.Equal(3.5m, resumen.GetProperty("promedio").GetDecimal());
        Assert.Equal(4, resumen.GetProperty("total").GetInt32());
        Assert.Equal(4, pagina.GetProperty("total").GetInt32());
        Assert.Equal([1, 0, 0, 2, 1], resumen.GetProperty("distribucion").EnumerateArray().Select(x => x.GetProperty("total").GetInt32()));
        Assert.Equal([1, 2, 3, 4, 5], resumen.GetProperty("distribucion").EnumerateArray().Select(x => x.GetProperty("estrellas").GetInt32()));
        Assert.Equal("n0", Assert.Single(pagina.GetProperty("elementos").EnumerateArray()).GetProperty("comentario").GetString()); // la más antigua
        var primera = await Json(cliente(null, ""), Ruta);
        Assert.Equal(10, primera.GetProperty("tamano").GetInt32());
        Assert.Equal("n3", primera.GetProperty("elementos")[0].GetProperty("comentario").GetString());
        foreach (var mala in new[] { "pagina=0", "tamano=0", "tamano=51" })
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente(null, "").GetAsync(Ruta + "?" + mala)).StatusCode);
    }

    [Fact]
    public async Task CadaUsuariaSoloVeYBorraLaSuya()
    {
        var (cadena, u) = await PrepararAsync(2);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var ana = cliente(u[0], "Cliente");
        var eva = cliente(u[1], "Cliente");
        await Ok(Poner(ana, 5, "de ana"));

        Assert.Equal(HttpStatusCode.NotFound, (await eva.GetAsync(Ruta + "/mia")).StatusCode);
        await Ok(eva.DeleteAsync(Ruta + "/mia"));
        await Ok(Poner(eva, 1, "de eva"));
        Assert.Equal("de ana", (await Json(ana, Ruta + "/mia")).GetProperty("comentario").GetString());
        await Ok(ana.DeleteAsync(Ruta + "/mia"));
        await Ok(ana.DeleteAsync(Ruta + "/mia"));
        await Ok(ana.DeleteAsync("/catalogo/playeras/no-existe/resenas/mia"));
        Assert.Equal(1, await Contar(cadena));
    }

    [Fact]
    public async Task LaAdministradoraOcultaYMuestraYNoSePuedeEvadir()
    {
        var (cadena, u) = await PrepararAsync(2);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var ana = cliente(u[0], "Cliente");
        var admin = cliente(Guid.NewGuid(), "Administrador");
        await Ok(Poner(ana, 1, "ofensiva", "Ana"));
        await Ok(Poner(cliente(u[1], "Cliente"), 5));
        var id = (await Json(admin, "/admin/resenas")).GetProperty("elementos").EnumerateArray()
            .Single(e => e.GetProperty("autora").GetString() == "Ana").GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente(null, "").PostAsync($"/admin/resenas/{id}/ocultar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ana.PostAsync($"/admin/resenas/{id}/mostrar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ana.GetAsync("/admin/resenas")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/admin/resenas/{Guid.NewGuid()}/ocultar", null)).StatusCode);
        await Ok(admin.PostAsync($"/admin/resenas/{id}/ocultar", null));
        await Ok(admin.PostAsync($"/admin/resenas/{id}/ocultar", null));

        var publica = await Json(ana, Ruta);
        Assert.Equal(1, publica.GetProperty("total").GetInt32());
        Assert.Equal(5m, publica.GetProperty("resumen").GetProperty("promedio").GetDecimal());
        Assert.True((await Json(ana, Ruta + "/mia")).GetProperty("oculta").GetBoolean());
        Assert.Equal(1, (await Json(admin, "/admin/resenas?oculta=true")).GetProperty("total").GetInt32());

        await Ok(Poner(ana, 2, "editada", "Ana"));
        Assert.True((await Json(ana, Ruta + "/mia")).GetProperty("oculta").GetBoolean());

        await Ok(ana.DeleteAsync(Ruta + "/mia"));
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync(Ruta + "/mia")).StatusCode);
        Assert.Equal(1, (await Json(admin, "/admin/resenas")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/admin/resenas/{id}/mostrar", null)).StatusCode);
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(cadena, "SELECT COUNT(*) FROM dbo.Resenas WHERE Comentario IS NULL AND Alias IS NULL AND Oculta = 1"));

        await Ok(Poner(ana, 1, "otra vez"));
        Assert.True((await Json(ana, Ruta + "/mia")).GetProperty("oculta").GetBoolean());
        Assert.Equal(1, (await Json(ana, Ruta)).GetProperty("total").GetInt32());

        await Ok(admin.PostAsync($"/admin/resenas/{id}/mostrar", null));
        Assert.Equal(2, (await Json(ana, Ruta)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task DespublicarOcultaTodoYRepublicarLoConserva()
    {
        var (cadena, u) = await PrepararAsync(2);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(u[0], "Cliente");
        await Ok(Poner(c, 5, "a"));
        await Ok(Poner(cliente(u[1], "Cliente"), 2, "b"));
        var antes = await c.GetStringAsync(Ruta);
        var miaAntes = await c.GetStringAsync(Ruta + "/mia");

        foreach (var (romper, reparar) in new[]
        {
            ("UPDATE dbo.Disenos SET Estado = 'Archivado'", "UPDATE dbo.Disenos SET Estado = 'Publicado'"),
            ("UPDATE dbo.Variantes SET Activa = 0", "UPDATE dbo.Variantes SET Activa = 1")
        })
        {
            await Sql(cadena, romper);
            var detalles = new List<string>();
            foreach (var r in new[] { await c.GetAsync(Ruta), await c.GetAsync(Ruta + "/mia"), await Poner(c, 1), await c.GetAsync("/catalogo/playeras/lobo") })
            {
                Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
                detalles.Add((await Cuerpo(r)).GetProperty("detail").GetString()!);
            }

            Assert.Single(detalles.Distinct()); // el mismo mensaje del catálogo
            Assert.Equal(2, await Contar(cadena));
            await Sql(cadena, reparar);
            Assert.Equal(antes, await c.GetStringAsync(Ruta));
            Assert.Equal(miaAntes, await c.GetStringAsync(Ruta + "/mia"));
        }
    }

    [Fact]
    public async Task ElOnceavoPutDelMinutoDa429PorUsuaria()
    {
        var (cadena, u) = await PrepararAsync(2);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var c = cliente(u[0], "Cliente");
        for (var i = 0; i < 10; i++) await Ok(Poner(c, 3));

        var r = await Poner(c, 3);

        Assert.Equal(HttpStatusCode.TooManyRequests, r.StatusCode);
        Assert.Equal(60, (await Cuerpo(r)).GetProperty("retryAfter").GetInt32());
        await Ok(Poner(cliente(u[1], "Cliente"), 3));
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(Ruta + "/mia")).StatusCode);
    }

    [Fact]
    public async Task PutSimultaneosNiDuplicanNiFallan()
    {
        var (cadena, u) = await PrepararAsync(12);
        var (f, cliente) = Sitio(cadena);
        await using var _f = f;
        var clientes = u.Select(id => cliente(id, "Cliente")).ToList();

        var misma = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Poner(clientes[0], 1 + i % 5)));
        var distintas = await Task.WhenAll(clientes.Skip(1).SelectMany(c => new[] { Poner(c, 4), Poner(c, 5) }));

        Assert.All(misma.Concat(distintas), r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        Assert.Equal(12, await Contar(cadena));
    }

    [Fact]
    public async Task LaMigracionEsAditivaConDatosYBorrarLaUsuariaBorraSuResena()
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = Nuevo(cadena);
        var migrador = c.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrador.MigrateAsync("AgregarListaDeseos");
        var producto = ProductoBase.Crear(71, "Playera", "T-SHIRT");
        var diseno = NuevoDiseno(producto);
        var conPedido = NuevaUsuaria("ana");
        var sinPedido = NuevaUsuaria("eva");
        c.AddRange(producto, diseno, conPedido, sinPedido);
        await c.SaveChangesAsync();
        c.Add(NuevoPedido(conPedido.Id, diseno));
        await c.SaveChangesAsync();

        await migrador.MigrateAsync();
        foreach (var u in new[] { conPedido.Id, sinPedido.Id })
            await c.Database.ExecuteSqlAsync($"INSERT dbo.Resenas (Id, UsuarioId, DisenoId, Estrellas, Oculta, CreadaUtc, ActualizadaUtc) VALUES (NEWID(), {u}, {diseno.Id}, 5, 0, SYSUTCDATETIME(), SYSUTCDATETIME())");
        await c.Database.ExecuteSqlAsync($"DELETE dbo.AspNetUsers WHERE Id = {sinPedido.Id}");

        Assert.Equal(1, await Contar(cadena));
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(cadena, "SELECT COUNT(*) FROM dbo.Pedidos"));
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(cadena, "SELECT COUNT(*) FROM dbo.Disenos"));
        await migrador.MigrateAsync("AgregarListaDeseos"); // y se revierte sin tocar lo anterior
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(cadena, "SELECT COUNT(*) FROM dbo.Pedidos"));
    }
}
