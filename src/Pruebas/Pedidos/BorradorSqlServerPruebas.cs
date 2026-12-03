using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Identidad;
using BlackHellHeim.Infraestructura.Persistencia;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Dobles;
using BlackHellHeim.Pruebas.Infraestructura.Persistencia;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>HU-30 (T011): despachadores concurrentes contra SQL Server real, con Printful doble (CE-002, CE-003).</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class BorradorSqlServerPruebas(ContenedorSqlServer sql)
{
    private async Task<string> PrepararAsync(int pedidos)
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = new ContextoBlackHellHeim(new DbContextOptionsBuilder<ContextoBlackHellHeim>().UseSqlServer(cadena).Options);
        await c.Database.MigrateAsync();
        var ahora = DateTimeOffset.UtcNow.AddMinutes(-1);
        var variante = Variante.Crear(ProductoBase.Crear(71, "Playera", "T-SHIRT"), 7001, "Black", "#111111", "M", 10m);
        var diseno = Diseno.Crear("Calavera", null, ahora);
        diseno.AsignarArte(ArchivoArte.Crear("https://a.test/a.png", "a.png", "image/png", 10, 4500, 5400, new string('a', 64), ahora), ahora);
        diseno.ReemplazarVariantes([variante], ahora);
        var ana = new Usuario { Id = Guid.NewGuid(), UserName = "ana", NormalizedUserName = "ANA", Email = "ana@blackhellheim.test" };
        c.AddRange(variante.ProductoBase, diseno, ana);
        await c.SaveChangesAsync();
        for (var i = 0; i < pedidos; i++)
        {
            var p = Pedido.Crear(ana.Id, $"k{i}", new string('0', 64), [new(diseno.Id, variante.Id, 1, 399m)], new("STANDARD", "E", 3, 7, 99m),
                new("Ana", "5512345678", "Calle 1", "CDMX", "CDMX", "06600"), ahora);
            p.MarcarPagado(ahora);
            c.AddRange(p, MensajeSalida.Crear(MensajeSalida.PedidoPagado, $$"""{"pedidoId":"{{p.Id}}","usuarioId":"{{ana.Id}}"}""", ahora),
                MensajeSalida.Crear(MensajeSalida.PedidoCreado, "{}", ahora));
        }

        await c.SaveChangesAsync();
        return cadena;
    }

    private static (IAsyncDisposable F, Func<ServicioDespachoSalida> Despachador) Sitio(string cadena, ProveedorPedidosFalso printful, bool confirmar = false)
    {
        var f = FabricaApiPruebas.Con(cadena).WithWebHostBuilder(b =>
        {
            b.UseSetting("Salida:Activa", "false"); // el ciclo lo dispara la prueba
            b.UseSetting("Printful:Token", "token-de-prueba-no-real");
            b.UseSetting("Printful:ConfirmarPedidosReales", confirmar ? "true" : "false");
            b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<IProveedorImpresion>(printful)));
        });
        return (f, () => ActivatorUtilities.CreateInstance<ServicioDespachoSalida>(f.Services));
    }

    private Task<int> Contar(string cadena, string tabla, string donde) => sql.ConsultarEscalarAsync<int>(cadena, $"SELECT COUNT(*) FROM dbo.{tabla} WHERE {donde}");

    [Fact]
    public async Task DiezDespachadoresConcurrentesProducenUnSoloBorradorPorPedido()
    {
        var cadena = await PrepararAsync(1);
        var printful = new ProveedorPedidosFalso();
        var (f, despachador) = Sitio(cadena, printful);
        await using var _ = f;

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => despachador().CicloAsync(default))));

        Assert.Single(printful.Creaciones);
        Assert.Empty(printful.Confirmaciones);
        Assert.Equal(1, await Contar(cadena, "BorradoresPedido", "Estado = 'Creado' AND PrintfulOrderId = '101'"));
        Assert.Equal(1, await Contar(cadena, "MensajesSalida", "Tipo = 'pedido.pagado' AND ProcesadoUtc IS NOT NULL AND Error IS NULL AND Intentos = 1"));
        Assert.Equal(1, await Contar(cadena, "MensajesSalida", "Tipo = 'pedido.creado' AND ProcesadoUtc IS NULL AND Intentos = 0"));
        Assert.Equal(1, await Contar(cadena, "Pedidos", "Estado = 'Pagado'"));
    }

    [Fact]
    public async Task ConLaBanderaElPedidoPasaAProduccionJuntoConElBorradorConfirmado()
    {
        var cadena = await PrepararAsync(1);
        var (f, despachador) = Sitio(cadena, new ProveedorPedidosFalso(), confirmar: true);
        await using var _ = f;

        await despachador().CicloAsync(default);

        Assert.Equal(1, await Contar(cadena, "BorradoresPedido", "Estado = 'Confirmado'"));
        Assert.Equal(1, await Contar(cadena, "Pedidos", "Estado = 'EnProduccion'"));
    }

    [Fact]
    public async Task LosMensajesFallidosConservanSuMotivo()
    {
        var cadena = await PrepararAsync(2);
        var printful = new ProveedorPedidosFalso { FalloAlCrear = new PedidoRechazadoException("Recipient: invalid zip " + new string('x', 600)) };
        var (f, despachador) = Sitio(cadena, printful);
        await using var _ = f;

        await despachador().CicloAsync(default);

        Assert.Equal(2, await Contar(cadena, "BorradoresPedido", "Estado = 'Fallido' AND Motivo LIKE '%invalid zip%' AND PrintfulOrderId IS NULL"));
        Assert.Equal(2, await Contar(cadena, "MensajesSalida", "ProcesadoUtc IS NOT NULL AND Error LIKE '%invalid zip%'"));
    }

    [Fact]
    public async Task UnaFallaTemporalDejaElMensajePendienteConProximoIntento()
    {
        var cadena = await PrepararAsync(1);
        var printful = new ProveedorPedidosFalso { FalloAlCrear = new ExcepcionCasoDeUso(ErrorUniforme.ProveedorFallo("c")) };
        var (f, despachador) = Sitio(cadena, printful);
        await using var _ = f;

        await despachador().CicloAsync(default);

        Assert.Equal(1, await Contar(cadena, "MensajesSalida", "ProcesadoUtc IS NULL AND Error IS NOT NULL AND Intentos = 1 AND ProximoIntentoUtc > SYSDATETIMEOFFSET()"));
        Assert.Equal(0, await Contar(cadena, "BorradoresPedido", "1=1"));
    }
}
