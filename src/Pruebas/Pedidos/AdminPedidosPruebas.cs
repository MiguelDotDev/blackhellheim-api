using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Autenticacion;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Creadoras;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>HU-38 por HTTP con dobles: roles, listado y filtros, detalle, entrega, ventas y registros.</summary>
public class AdminPedidosPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private static readonly DateTimeOffset Base = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] DatosDomicilio = ["ZZDESTINATARIO", "5598765432", "ZZCALLE 99", "ZZCIUDAD", "ZZENTIDAD", "99887"];

    private sealed class Registros : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lineas { get; } = new();
        public ILogger CreateLogger(string categoria) => this;
        public IDisposable? BeginScope<T>(T estado) where T : notnull => null;
        public bool IsEnabled(LogLevel nivel) => true;
        public void Log<T>(LogLevel nivel, EventId id, T estado, Exception? e, Func<T, Exception?, string> formato) => Lineas.Enqueue(formato(estado, e) + e);
        public void Dispose() { }
    }

    private sealed record Sitio(
        RepositorioCarritosEnMemoria Catalogo, RepositorioPedidosEnMemoria Pedidos, RepositorioCodigosEnMemoria Codigos, Registros Registros,
        Func<Guid?, string, HttpClient> Cliente)
    {
        public HttpClient Admin() => Cliente(Guid.NewGuid(), "Administrador");
    }

    private Sitio Preparar()
    {
        var catalogo = new RepositorioCarritosEnMemoria();
        var pedidos = new RepositorioPedidosEnMemoria();
        var codigos = new RepositorioCodigosEnMemoria();
        var registros = new Registros();
        var f = fabrica.WithWebHostBuilder(b =>
        {
            b.ConfigureLogging(l => l.AddProvider(registros));
            b.ConfigureServices(s =>
            {
                s.AddSingleton<IRepositorioCarritos>(catalogo);
                s.AddSingleton<IRepositorioPedidos>(pedidos);
                s.AddSingleton<IRepositorioCodigosCreadora>(codigos);
            });
        });
        return new Sitio(catalogo, pedidos, codigos, registros, (usuaria, rol) =>
        {
            var c = f.CreateClient();
            if (usuaria is { } id)
            {
                using var ambito = f.Services.CreateScope();
                var token = ambito.ServiceProvider.GetRequiredService<IEmisorTokens>().CrearTokenAcceso(new UsuarioIdentidad(id, "u@blackhellheim.test", rol));
                c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return c;
        });
    }

    /// <summary>Pedido de 5 piezas por 1329; avanza solo con los métodos del dominio.</summary>
    private static Pedido Sembrar(Sitio s, EstadoPedido estado = EstadoPedido.PendientePago, int minutos = 0, string? codigo = null, Guid? usuaria = null)
    {
        var d = s.Catalogo.AgregarDiseno("calavera" + s.Catalogo.Disenos.Count);
        var m = s.Catalogo.AgregarVariante("Black", "M");
        var l = s.Catalogo.AgregarVariante("White", "L");
        s.Catalogo.Relacionar(d, m);
        s.Catalogo.Relacionar(d, l);
        var p = Pedido.Crear(usuaria ?? Guid.NewGuid(), Guid.NewGuid().ToString("N"), new string('a', 64),
            [new LineaNuevaPedido(d.Id, m.Id, 2, 200m), new LineaNuevaPedido(d.Id, l.Id, 3, 250m)],
            new EnvioPedido("METODOINTERNO", "Envío estándar", 5, 9, 179m),
            new DomicilioPedido(DatosDomicilio[0], DatosDomicilio[1], DatosDomicilio[2], DatosDomicilio[3], DatosDomicilio[4], DatosDomicilio[5]),
            Base.AddMinutes(minutos), codigo);
        Avanzar(p, estado);
        s.Pedidos.Pedidos.Add(p);
        return p;
    }

    internal static void Avanzar(Pedido p, EstadoPedido destino)
    {
        var t = Base.AddHours(1);
        if (destino == EstadoPedido.PendientePago) return;
        if (destino == EstadoPedido.Cancelado) { p.Cancelar(t); return; }
        p.MarcarPagado(t);
        if (destino == EstadoPedido.Pagado) return;
        if (destino == EstadoPedido.Reembolsado) { p.Reembolsar(t); return; }
        p.IniciarProduccion(t);
        if (destino == EstadoPedido.EnProduccion) return;
        p.Enviar(t);
        if (destino == EstadoPedido.Entregado) p.Entregar(t);
    }

    private static async Task<JsonElement> Leer(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<JsonElement> Json(HttpClient c, string ruta)
    {
        var r = await c.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await Leer(r);
    }

    private static Task<HttpResponseMessage> Entregar(HttpClient c, Guid id) => c.PostAsync($"/admin/pedidos/{id}/entregar", null);

    private static List<Guid> Ids(JsonElement pagina) => [.. pagina.GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("id").GetGuid())];

    private static string[] Campos(JsonElement e) => [.. e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("GET", "/admin/pedidos")]
    [InlineData("GET", "/admin/pedidos/{id}")]
    [InlineData("POST", "/admin/pedidos/{id}/entregar")]
    [InlineData("GET", "/admin/ventas")]
    public async Task CadaRutaExigeAdministradorYNoEntregaDatos(string metodo, string ruta)
    {
        var s = Preparar();
        var ana = Guid.NewGuid();
        var propio = Sembrar(s, EstadoPedido.Enviado, usuaria: ana);
        var ajeno = Sembrar(s, EstadoPedido.Enviado);

        foreach (var pedido in new[] { propio, ajeno })
        foreach (var (cliente, esperado) in new[] { (s.Cliente(null, ""), HttpStatusCode.Unauthorized), (s.Cliente(ana, "Cliente"), HttpStatusCode.Forbidden) })
        {
            var r = await cliente.SendAsync(new HttpRequestMessage(new HttpMethod(metodo), ruta.Replace("{id}", pedido.Id.ToString())));

            Assert.Equal(esperado, r.StatusCode);
            var cuerpo = await r.Content.ReadAsStringAsync();
            Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
            Assert.DoesNotContain("ZZ", cuerpo);
            Assert.DoesNotContain("1329", cuerpo);
            Assert.Equal(EstadoPedido.Enviado, pedido.Estado);
        }
    }

    [Fact]
    public async Task ElListadoTraeTodosDelMasRecienteAlMasAntiguoSinDatosPersonales()
    {
        var s = Preparar();
        s.Codigos.Agregar("ANA10");
        var ana = Guid.NewGuid();
        var viejo = Sembrar(s, minutos: 0);
        var nuevo = Sembrar(s, EstadoPedido.Pagado, 20, "ANA10", ana);
        var medio = Sembrar(s, minutos: 10);

        var r = await s.Admin().GetAsync("/admin/pedidos");
        var texto = await r.Content.ReadAsStringAsync();
        var j = await Leer(r);

        Assert.Equal([nuevo.Id, medio.Id, viejo.Id], Ids(j));
        Assert.Equal((1, 10, 3), (j.GetProperty("pagina").GetInt32(), j.GetProperty("tamano").GetInt32(), j.GetProperty("total").GetInt32()));
        var e = j.GetProperty("elementos")[0];
        Assert.Equal(["clienteId", "codigoCreadora", "creadoUtc", "estado", "id", "piezas", "totalMxn"], Campos(e));
        Assert.Equal((ana, "Pagado", 1329m, 5, "ANA10"), (e.GetProperty("clienteId").GetGuid(), e.GetProperty("estado").GetString(),
            e.GetProperty("totalMxn").GetDecimal(), e.GetProperty("piezas").GetInt32(), e.GetProperty("codigoCreadora").GetString()));
        Assert.Equal(JsonValueKind.Null, j.GetProperty("elementos")[1].GetProperty("codigoCreadora").ValueKind);
        Assert.All(DatosDomicilio, d => Assert.DoesNotContain(d, texto));
    }

    [Fact]
    public async Task PaginaYFueraDeRangoQuedaVacia()
    {
        var s = Preparar();
        var ids = Enumerable.Range(0, 12).Select(i => Sembrar(s, minutos: i).Id).Reverse().ToList();
        var c = s.Admin();

        Assert.Equal(ids.Skip(5).Take(5), Ids(await Json(c, "/admin/pedidos?pagina=2&tamano=5")));
        Assert.Equal(12, Ids(await Json(c, "/admin/pedidos?tamano=50")).Count);
        var enorme = await Json(c, $"/admin/pedidos?pagina={int.MaxValue}&tamano=50");
        Assert.Empty(Ids(enorme));
        Assert.Equal(12, enorme.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task LosFiltrosDeEstadoCodigoYSoloComprasSeCombinan()
    {
        var s = Preparar();
        s.Codigos.Agregar("ANA10");
        s.Codigos.Agregar("LEO10");
        var porEstado = Enum.GetValues<EstadoPedido>().Select((e, i) => (e, p: Sembrar(s, e, i, "ANA10"))).ToDictionary(x => x.e, x => x.p.Id);
        var otro = Sembrar(s, EstadoPedido.Pagado, 20, "LEO10");
        var sinCodigo = Sembrar(s, EstadoPedido.Pagado, 30);
        var c = s.Admin();
        Guid[] compras = [porEstado[EstadoPedido.Entregado], porEstado[EstadoPedido.Enviado], porEstado[EstadoPedido.EnProduccion], porEstado[EstadoPedido.Pagado]];

        Assert.Equal([sinCodigo.Id, otro.Id, porEstado[EstadoPedido.Pagado]], Ids(await Json(c, "/admin/pedidos?estado=Pagado")));
        Assert.Equal(7, (await Json(c, "/admin/pedidos?codigo=%20ana10%20")).GetProperty("total").GetInt32());
        var soloCompras = await Json(c, "/admin/pedidos?codigo=ANA10&soloCompras=true");
        Assert.Equal(compras, Ids(soloCompras));
        Assert.Equal(4, soloCompras.GetProperty("total").GetInt32());
        Assert.Equal(6, (await Json(c, "/admin/pedidos?soloCompras=true")).GetProperty("total").GetInt32());
        Assert.Equal([porEstado[EstadoPedido.Enviado]], Ids(await Json(c, "/admin/pedidos?codigo=ANA10&soloCompras=true&estado=Enviado")));
        Assert.Empty(Ids(await Json(c, "/admin/pedidos?codigo=ANA10&soloCompras=true&estado=Cancelado")));
        Assert.Equal(7, (await Json(c, "/admin/pedidos?codigo=ANA10&soloCompras=false")).GetProperty("total").GetInt32());
        Assert.Empty(Ids(await Json(c, "/admin/pedidos?codigo=NADA1")));
    }

    [Theory]
    [InlineData("pagina=0", "pagina")]
    [InlineData("tamano=0", "tamano")]
    [InlineData("tamano=51", "tamano")]
    [InlineData("estado=Otro", "estado")]
    [InlineData("estado=pagado", "estado")]
    [InlineData("estado=3", "estado")]
    [InlineData("estado=", "estado")]
    [InlineData("codigo=a", "codigo")]
    [InlineData("codigo=", "codigo")]
    public async Task LosParametrosInvalidosDan400ConElCampo(string consulta, string campo)
    {
        var r = await Preparar().Admin().GetAsync("/admin/pedidos?" + consulta);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True((await Leer(r)).GetProperty("errores").TryGetProperty(campo, out _));
    }

    [Fact]
    public async Task ElDetalleTraeElDomicilioSinCacheYSinDatosInternos()
    {
        var s = Preparar();
        var p = Sembrar(s, EstadoPedido.Pagado);

        var r = await s.Admin().GetAsync($"/admin/pedidos/{p.Id}");
        var texto = await r.Content.ReadAsStringAsync();
        var j = await Leer(r);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(r.Headers.CacheControl!.NoStore);
        Assert.Equal(["actualizadoUtc", "clienteId", "codigoCreadora", "creadoUtc", "domicilio", "envioMxn", "estado", "id", "lineas", "metodoEnvioNombre", "pagadoUtc", "piezas", "subtotalMxn", "totalMxn"], Campos(j));
        Assert.Equal("ZZCALLE 99", j.GetProperty("domicilio").GetProperty("calle").GetString());
        Assert.Equal((p.UsuarioId, 5, 1150m, 179m, 1329m), (j.GetProperty("clienteId").GetGuid(), j.GetProperty("piezas").GetInt32(),
            j.GetProperty("subtotalMxn").GetDecimal(), j.GetProperty("envioMxn").GetDecimal(), j.GetProperty("totalMxn").GetDecimal()));
        Assert.DoesNotContain("METODOINTERNO", texto);
        Assert.DoesNotContain(p.ClaveIdempotencia, texto);
        Assert.DoesNotContain(p.HuellaCuerpo, texto);
    }

    [Fact]
    public async Task UnPedidoInexistenteDa404EnDetalleYEntrega()
    {
        var c = Preparar().Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/admin/pedidos/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Entregar(c, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task UnPedidoEnviadoSeEntregaUnaVez()
    {
        var s = Preparar();
        var p = Sembrar(s, EstadoPedido.Enviado);
        var c = s.Admin();

        var r = await Entregar(c, p.Id);
        var j = await Leer(r);
        var repetida = await Entregar(c, p.Id);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(r.Headers.CacheControl!.NoStore);
        Assert.Equal(("Entregado", "ZZCALLE 99"), (j.GetProperty("estado").GetString(), j.GetProperty("domicilio").GetProperty("calle").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, repetida.StatusCode);
        Assert.Equal("transicion_invalida", (await Leer(repetida)).GetProperty("codigo").GetString());
        Assert.Empty(s.Pedidos.Mensajes);
    }

    [Theory]
    [InlineData(EstadoPedido.PendientePago)]
    [InlineData(EstadoPedido.Pagado)]
    [InlineData(EstadoPedido.EnProduccion)]
    [InlineData(EstadoPedido.Entregado)]
    [InlineData(EstadoPedido.Cancelado)]
    [InlineData(EstadoPedido.Reembolsado)]
    public async Task FueraDeEnviadoEntregarDa409SinCambios(EstadoPedido estado)
    {
        var s = Preparar();
        var p = Sembrar(s, estado);
        var antes = p.ActualizadoUtc;

        var r = await Entregar(s.Admin(), p.Id);
        var j = await Leer(r);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("transicion_invalida", j.GetProperty("codigo").GetString());
        Assert.Contains(estado.ToString(), j.GetProperty("detail").GetString());
        Assert.DoesNotContain("ZZ", j.ToString());
        Assert.Equal((estado, antes), (p.Estado, p.ActualizadoUtc));
    }

    [Fact]
    public async Task SiElPedidoCambioAlMismoTiempoEntregarDa409()
    {
        var s = Preparar();
        var p = Sembrar(s, EstadoPedido.Enviado);
        s.Pedidos.ConflictosPendientes = 1;

        var r = await Entregar(s.Admin(), p.Id);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("conflicto", (await Leer(r)).GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task SinDatosLasVentasSonCeroYSinCodigos()
    {
        var j = await Json(Preparar().Admin(), "/admin/ventas");

        Assert.Equal(["pedidosEntregados", "porCodigo", "totalEntregadoMxn"], Campos(j));
        Assert.Equal((0, 0m, 0), (j.GetProperty("pedidosEntregados").GetInt32(), j.GetProperty("totalEntregadoMxn").GetDecimal(), j.GetProperty("porCodigo").GetArrayLength()));
    }

    [Fact]
    public async Task LasVentasCuentanEntregadosYLasComprasDesdePagado()
    {
        var s = Preparar();
        s.Codigos.Agregar("ZETA1");
        s.Codigos.Agregar("ANA10", "Ana");
        s.Codigos.Agregar("NADIE1");
        s.Codigos.Inactivos.Add("NADIE1");
        foreach (var estado in Enum.GetValues<EstadoPedido>()) Sembrar(s, estado, codigo: "ANA10");
        Sembrar(s, EstadoPedido.Pagado, codigo: "ZETA1");
        Sembrar(s, EstadoPedido.Entregado); // sin código: solo en el global

        var j = await Json(s.Admin(), "/admin/ventas");

        Assert.Equal((2, 2658m), (j.GetProperty("pedidosEntregados").GetInt32(), j.GetProperty("totalEntregadoMxn").GetDecimal()));
        var codigos = j.GetProperty("porCodigo").EnumerateArray().ToList();
        Assert.Equal(["activo", "codigo", "compras", "nombreCreadora", "pedidosEntregados", "totalComprasMxn", "totalEntregadoMxn"], Campos(codigos[0]));
        Assert.Equal(
            [("ANA10", 1, 1329m, 4, 5316m), ("NADIE1", 0, 0m, 0, 0m), ("ZETA1", 0, 0m, 1, 1329m)],
            codigos.Select(c => (c.GetProperty("codigo").GetString()!, c.GetProperty("pedidosEntregados").GetInt32(), c.GetProperty("totalEntregadoMxn").GetDecimal(),
                c.GetProperty("compras").GetInt32(), c.GetProperty("totalComprasMxn").GetDecimal())));
        Assert.Equal("Ana", codigos[0].GetProperty("nombreCreadora").GetString());
    }

    [Fact]
    public async Task ElDomicilioNoApareceEnLosRegistros()
    {
        var s = Preparar();
        var p = Sembrar(s, EstadoPedido.Enviado);
        var c = s.Admin();

        await c.GetAsync("/admin/pedidos");
        await c.GetAsync($"/admin/pedidos/{p.Id}");
        await Entregar(c, p.Id);
        await Entregar(c, p.Id);
        await s.Cliente(Guid.NewGuid(), "Cliente").GetAsync($"/admin/pedidos/{p.Id}");
        await c.GetAsync("/admin/ventas");

        Assert.NotEmpty(s.Registros.Lineas);
        Assert.All(DatosDomicilio, d => Assert.DoesNotContain(s.Registros.Lineas, l => l.Contains(d, StringComparison.OrdinalIgnoreCase)));
    }
}
