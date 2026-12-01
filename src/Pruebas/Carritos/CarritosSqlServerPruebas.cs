using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BlackHellHeim.Pruebas.Carritos;

/// <summary>T014: el carrito contra SQL Server real (restricciones, cascada, concurrencia) y CE-002.</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class CarritosSqlServerPruebas(ContenedorSqlServer sql)
{
    private static readonly DateTimeOffset Ahora = DateTimeOffset.UtcNow;
    private int _variantePrintful = 5000;

    private sealed record Escenario(string Cadena, Guid UsuarioId, Diseno Calavera, Diseno Lobo, Variante Compartida, Variante SoloCalavera, Variante SoloLobo);

    private static ContextoBlackHellHeim Nuevo(string cadena) => new(new DbContextOptionsBuilder<ContextoBlackHellHeim>().UseSqlServer(cadena).Options);

    private Diseno NuevoDiseno(string nombre, params Variante[] variantes)
    {
        var arte = ArchivoArte.Crear($"https://a.test/{Guid.NewGuid():N}.png", $"{Guid.NewGuid():N}.png", "image/png", 10, 4500, 5400,
            Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), Ahora);
        var d = Diseno.Crear(nombre, null, Ahora);
        d.AsignarArte(arte, Ahora);
        d.ReemplazarVariantes(variantes, Ahora);
        d.CambiarEstado(EstadoDiseno.Publicado, Ahora);
        return d;
    }

    private Variante Var(ProductoBase p, string color, string talla, decimal costo) =>
        Variante.Crear(p, _variantePrintful++, color, "#111111", talla, costo);

    private async Task<Escenario> PrepararAsync(Func<string, Task>? antes = null)
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = Nuevo(cadena);
        await c.Database.MigrateAsync();
        var producto = ProductoBase.Crear(71, "Playera", "T-SHIRT");
        var compartida = Var(producto, "Black", "M", 10m);
        var soloCalavera = Var(producto, "White", "S", 12m);
        var soloLobo = Var(producto, "Black", "L", 14m);
        var calavera = NuevoDiseno("Calavera", compartida, soloCalavera);
        var lobo = NuevoDiseno("Lobo", compartida, soloLobo);
        var usuario = new Usuario { Id = Guid.NewGuid(), UserName = "clienta", NormalizedUserName = "CLIENTA", Email = "c@blackhellheim.test" };
        c.ProductosBase.Add(producto);
        c.Disenos.AddRange(calavera, lobo);
        c.Users.Add(usuario);
        await c.SaveChangesAsync();
        if (antes is not null) await antes(cadena);
        return new Escenario(cadena, usuario.Id, calavera, lobo, compartida, soloCalavera, soloLobo);
    }

    private static async Task<int> EjecutarAsync(string cadena, string sqlTexto, params SqlParameter[] parametros)
    {
        await using var conexion = new SqlConnection(cadena);
        await conexion.OpenAsync();
        await using var comando = conexion.CreateCommand();
        comando.CommandText = sqlTexto;
        comando.Parameters.AddRange(parametros);
        return await comando.ExecuteNonQueryAsync();
    }

    private static Task<int> InsertarCarritoAsync(string cadena, Guid carrito, Guid usuario) =>
        EjecutarAsync(cadena, "INSERT dbo.Carritos (Id, UsuarioId, ActualizadoUtc) VALUES (@c, @u, SYSUTCDATETIME())",
            new SqlParameter("@c", carrito), new SqlParameter("@u", usuario));

    private static Task<int> InsertarLineaAsync(string cadena, Guid carrito, Guid diseno, Guid variante, int cantidad) =>
        EjecutarAsync(cadena, "INSERT dbo.LineasCarrito (Id, CarritoId, DisenoId, VarianteId, Cantidad) VALUES (NEWID(), @c, @d, @v, @n)",
            new SqlParameter("@c", carrito), new SqlParameter("@d", diseno), new SqlParameter("@v", variante), new SqlParameter("@n", cantidad));

    // --- Restricciones ---
    [Fact]
    public async Task UnaUsuariaNoPuedeTenerDosCarritos()
    {
        var e = await PrepararAsync();
        await InsertarCarritoAsync(e.Cadena, Guid.NewGuid(), e.UsuarioId);

        var ex = await Assert.ThrowsAsync<SqlException>(() => InsertarCarritoAsync(e.Cadena, Guid.NewGuid(), e.UsuarioId));

        Assert.Contains(ex.Number, new[] { 2601, 2627 });
    }

    [Fact]
    public async Task UnCarritoNoPuedeTenerDosVecesLaMismaPareja_PeroElMismoVarianteEnOtroDisenoSi()
    {
        var e = await PrepararAsync();
        var carrito = Guid.NewGuid();
        await InsertarCarritoAsync(e.Cadena, carrito, e.UsuarioId);
        await InsertarLineaAsync(e.Cadena, carrito, e.Calavera.Id, e.Compartida.Id, 1);

        await InsertarLineaAsync(e.Cadena, carrito, e.Lobo.Id, e.Compartida.Id, 1); // otro diseño, misma variante
        var ex = await Assert.ThrowsAsync<SqlException>(() => InsertarLineaAsync(e.Cadena, carrito, e.Calavera.Id, e.Compartida.Id, 2));

        Assert.Contains(ex.Number, new[] { 2601, 2627 });
        Assert.Equal(2, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.LineasCarrito"));
    }

    [Fact]
    public async Task LaParejaDebeExistirEnDisenosVariantes()
    {
        var e = await PrepararAsync();
        var carrito = Guid.NewGuid();
        await InsertarCarritoAsync(e.Cadena, carrito, e.UsuarioId);

        // La variante y el diseño existen, pero la variante solo pertenece al otro diseño.
        var ex = await Assert.ThrowsAsync<SqlException>(() => InsertarLineaAsync(e.Cadena, carrito, e.Calavera.Id, e.SoloLobo.Id, 1));

        Assert.Equal(547, ex.Number);
        Assert.Equal(0, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.LineasCarrito"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    [InlineData(-1)]
    public async Task LaCantidadDebeEstarEntreUnoYDiez(int cantidad)
    {
        var e = await PrepararAsync();
        var carrito = Guid.NewGuid();
        await InsertarCarritoAsync(e.Cadena, carrito, e.UsuarioId);

        var ex = await Assert.ThrowsAsync<SqlException>(() => InsertarLineaAsync(e.Cadena, carrito, e.Calavera.Id, e.Compartida.Id, cantidad));

        // 547 = CHECK; -1 ni cabe en tinyint (220): la columna también lo rechaza.
        Assert.Contains(ex.Number, new[] { 547, 220 });
    }

    [Fact]
    public async Task BorrarLaUsuariaBorraSuCarritoYSusLineasEnCascada()
    {
        var e = await PrepararAsync();
        var carrito = Guid.NewGuid();
        await InsertarCarritoAsync(e.Cadena, carrito, e.UsuarioId);
        await InsertarLineaAsync(e.Cadena, carrito, e.Calavera.Id, e.Compartida.Id, 1);

        await EjecutarAsync(e.Cadena, "DELETE FROM dbo.AspNetUsers WHERE Id = @u", new SqlParameter("@u", e.UsuarioId));

        Assert.Equal(0, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.Carritos"));
        Assert.Equal(0, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.LineasCarrito"));
    }

    [Fact]
    public async Task BorrarUnCarritoBorraSusLineasPeroNuncaElDisenoNiLaVariante()
    {
        var e = await PrepararAsync();
        var carrito = Guid.NewGuid();
        await InsertarCarritoAsync(e.Cadena, carrito, e.UsuarioId);
        await InsertarLineaAsync(e.Cadena, carrito, e.Calavera.Id, e.Compartida.Id, 1);

        await EjecutarAsync(e.Cadena, "DELETE FROM dbo.Carritos");

        Assert.Equal(0, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.LineasCarrito"));
        Assert.Equal(2, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.Disenos"));
        Assert.Equal(3, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.Variantes"));
    }

    // --- De extremo a extremo con el repositorio real ---
    private (IAsyncDisposable F, HttpClient C) Cliente(Escenario e, BlackHellHeim.Aplicacion.Impresion.IProveedorImpresion? impresion = null)
    {
        var proveedor = new ProveedorTipoCambioFalso { Tasa = new TasaProveedor(ServicioTipoCambio.Hoy(TimeProvider.System), 18m) };
        var f = FabricaApiPruebas.Con(e.Cadena).WithWebHostBuilder(b =>
            b.ConfigureServices(s =>
            {
                s.Replace(ServiceDescriptor.Singleton<IProveedorTipoCambio>(proveedor));
                if (impresion is not null) s.Replace(ServiceDescriptor.Singleton(impresion));
            }));
        var c = f.CreateClient();
        using var ambito = f.Services.CreateScope();
        var token = ambito.ServiceProvider.GetRequiredService<IEmisorTokens>()
            .CrearTokenAcceso(new UsuarioIdentidad(e.UsuarioId, "c@blackhellheim.test", "Cliente"));
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (f, c);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task ElCarritoSeGuardaYSeLeeConPreciosDelServidorYLaMismaVarianteEnDosDisenosSonDosLineas()
    {
        var e = await PrepararAsync();
        var (f, c) = Cliente(e);
        await using var _ = f;

        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/carrito/lineas/calavera/{e.Compartida.Id}", new { cantidad = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/carrito/lineas/lobo/{e.Compartida.Id}", new { cantidad = 1 })).StatusCode);
        var carrito = await Json(await c.GetAsync("/carrito"));

        Assert.Equal(2, carrito.GetProperty("lineas").GetArrayLength());
        Assert.All(carrito.GetProperty("lineas").EnumerateArray(), l =>
        {
            Assert.True(l.GetProperty("disponible").GetBoolean());
            Assert.True(l.GetProperty("precioUnitarioMxn").GetDecimal() > 0);
        });
        Assert.Equal(3, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT SUM(CAST(Cantidad AS int)) FROM dbo.LineasCarrito"));
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.Carritos"));
    }

    // --- Cotizar envío (HU-26) con el repositorio real y Printful doble ---
    [Fact]
    public async Task CotizarEnvioTraduceLasParejasAIdsDePrintfulYRechazaLasInvalidasConSqlServerReal()
    {
        var e = await PrepararAsync();
        var printful = new BlackHellHeim.Pruebas.Dobles.ProveedorEnviosFalso();
        var (f, c) = Cliente(e, printful);
        await using var _ = f;
        var domicilio = new { estado = "Jalisco", ciudad = "Guadalajara", codigoPostal = "44100" };

        var ok = await c.PostAsJsonAsync("/envios/cotizar", new
        {
            domicilio,
            lineas = new object[]
            {
                new { disenoSlug = "calavera", varianteId = e.Compartida.Id, cantidad = 2 },
                new { disenoSlug = "lobo", varianteId = e.Compartida.Id, cantidad = 1 }, // mismo varianteId, otro diseño: otra línea
                new { disenoSlug = "lobo", varianteId = e.SoloLobo.Id, cantidad = 3 }
            }
        });
        var ajena = await c.PostAsJsonAsync("/envios/cotizar", new
        {
            domicilio, lineas = new[] { new { disenoSlug = "calavera", varianteId = e.SoloLobo.Id, cantidad = 1 } }
        });
        await EjecutarAsync(e.Cadena, "UPDATE dbo.Disenos SET Estado = 'Archivado' WHERE Slug = 'lobo'");
        var archivado = await c.PostAsJsonAsync("/envios/cotizar", new
        {
            domicilio, lineas = new[] { new { disenoSlug = "lobo", varianteId = e.Compartida.Id, cantidad = 1 } }
        });

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var metodo = (await Json(ok))[0];
        Assert.Equal(JsonValueKind.Number, metodo.GetProperty("costoMxn").ValueKind);
        Assert.True(metodo.GetProperty("costoMxn").GetInt32() > 0);
        var solicitud = Assert.Single(printful.Solicitudes);
        Assert.Equal("44100", solicitud.CodigoPostal);
        Assert.Equal(
            [(e.Compartida.PrintfulVarianteId, 1), (e.Compartida.PrintfulVarianteId, 2), (e.SoloLobo.PrintfulVarianteId, 3)],
            solicitud.Lineas.Select(l => (l.VarianteIdProveedor, l.Cantidad)).OrderBy(l => l.VarianteIdProveedor).ThenBy(l => l.Cantidad));
        Assert.Equal(HttpStatusCode.BadRequest, ajena.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, archivado.StatusCode);
        Assert.Single(printful.Solicitudes); // los rechazos no llegaron a Printful
    }

    [Fact]
    public async Task UnaVarianteDeOtroDisenoOUnDisenoNoPublicadoDa400Reales()
    {
        var e = await PrepararAsync();
        var (f, c) = Cliente(e);
        await using var _ = f;

        var ajena = await c.PutAsJsonAsync($"/carrito/lineas/calavera/{e.SoloLobo.Id}", new { cantidad = 1 });
        await EjecutarAsync(e.Cadena, "UPDATE dbo.Disenos SET Estado = 'Archivado' WHERE Slug = 'lobo'");
        var archivado = await c.PutAsJsonAsync($"/carrito/lineas/lobo/{e.Compartida.Id}", new { cantidad = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, ajena.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, archivado.StatusCode);
        Assert.Equal(0, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.LineasCarrito"));
    }

    [Fact]
    public async Task UnaVarianteDesactivadaDespuesQuedaNoDisponibleYNoSumaAlTotal()
    {
        var e = await PrepararAsync();
        var (f, c) = Cliente(e);
        await using var _ = f;
        await c.PutAsJsonAsync($"/carrito/lineas/calavera/{e.Compartida.Id}", new { cantidad = 1 });
        await c.PutAsJsonAsync($"/carrito/lineas/calavera/{e.SoloCalavera.Id}", new { cantidad = 1 });
        await EjecutarAsync(e.Cadena, "UPDATE dbo.Variantes SET Activa = 0 WHERE Id = @v", new SqlParameter("@v", e.Compartida.Id));

        var carrito = await Json(await c.GetAsync("/carrito"));

        var lineas = carrito.GetProperty("lineas").EnumerateArray().ToList();
        var caida = lineas.Single(l => l.GetProperty("varianteId").GetGuid() == e.Compartida.Id);
        var viva = lineas.Single(l => l.GetProperty("varianteId").GetGuid() == e.SoloCalavera.Id);
        Assert.False(caida.GetProperty("disponible").GetBoolean());
        Assert.Equal(JsonValueKind.Null, caida.GetProperty("precioUnitarioMxn").ValueKind);
        Assert.Equal(viva.GetProperty("subtotalMxn").GetDecimal(), carrito.GetProperty("totalMxn").GetDecimal());
        // Una línea no disponible se puede quitar.
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/carrito/lineas/calavera/{e.Compartida.Id}", new { cantidad = 0 })).StatusCode);
    }

    [Fact]
    public async Task DiezPeticionesConcurrentesSobreLaMismaLineaNuevaDejanUnaSolaFilaSinErrores()
    {
        var e = await PrepararAsync();
        var (f, c) = Cliente(e);
        await using var _ = f;

        var respuestas = await Task.WhenAll(Enumerable.Range(1, 10)
            .Select(i => c.PutAsJsonAsync($"/carrito/lineas/calavera/{e.Compartida.Id}", new { cantidad = i })));

        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.Carritos"));
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.LineasCarrito"));
    }

    [Fact]
    public async Task FusionarSumaContraLoGuardadoYVaciarBorraLasLineas()
    {
        var e = await PrepararAsync();
        var (f, c) = Cliente(e);
        await using var _ = f;
        await c.PutAsJsonAsync($"/carrito/lineas/calavera/{e.Compartida.Id}", new { cantidad = 7 });

        var fusion = await Json(await c.PostAsJsonAsync("/carrito/fusionar", new
        {
            lineas = new object[]
            {
                new { disenoSlug = "calavera", varianteId = e.Compartida.Id, cantidad = 6 },
                new { disenoSlug = "lobo", varianteId = e.SoloLobo.Id, cantidad = 2 },
                new { disenoSlug = "calavera", varianteId = e.SoloLobo.Id, cantidad = 1 }
            }
        }));
        var vaciar = await c.DeleteAsync("/carrito");

        Assert.Equal(2, fusion.GetProperty("carrito").GetProperty("lineas").GetArrayLength());
        Assert.Equal(1, fusion.GetProperty("omitidas").GetArrayLength());
        Assert.Contains(fusion.GetProperty("carrito").GetProperty("lineas").EnumerateArray(),
            l => l.GetProperty("cantidad").GetInt32() == 10);
        Assert.Equal(HttpStatusCode.NoContent, vaciar.StatusCode);
        Assert.Equal(0, await sql.ConsultarEscalarAsync<int>(e.Cadena, "SELECT COUNT(*) FROM dbo.LineasCarrito"));
    }

    [Fact]
    public async Task CE002_ConsultarUnCarritoDeVeinteLineasTardaMenosDe500Ms()
    {
        var e = await PrepararAsync(async cadena =>
        {
            await using var c = Nuevo(cadena);
            var producto = await c.ProductosBase.SingleAsync();
            var variantes = Enumerable.Range(0, 20).Select(i => Var(producto, "Color" + i, "M", 10m + i)).ToArray();
            c.Disenos.Add(NuevoDiseno("Gigante", variantes));
            await c.SaveChangesAsync();
        });
        var (f, c) = Cliente(e);
        await using var _ = f;
        var ids = await ListarVariantesAsync(e.Cadena);
        foreach (var id in ids) Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/carrito/lineas/gigante/{id}", new { cantidad = 1 })).StatusCode);

        await c.GetAsync("/carrito"); // calienta (JIT, plan de consulta, tipo de cambio)
        var reloj = Stopwatch.StartNew();
        var r = await c.GetAsync("/carrito");
        reloj.Stop();

        Assert.Equal(20, (await Json(r)).GetProperty("lineas").GetArrayLength());
        Assert.True(reloj.ElapsedMilliseconds < 500, $"tardó {reloj.ElapsedMilliseconds} ms");
    }

    private static async Task<List<Guid>> ListarVariantesAsync(string cadena)
    {
        await using var c = Nuevo(cadena);
        return await c.Variantes.Where(v => v.Color.StartsWith("Color")).Select(v => v.Id).ToListAsync();
    }
}
