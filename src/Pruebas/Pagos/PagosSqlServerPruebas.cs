using System.Text.Json;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Pagos;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Aplicacion.Webhooks;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Identidad;
using BlackHellHeim.Infraestructura.Pedidos;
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

namespace BlackHellHeim.Pruebas.Pagos;

/// <summary>T004, T009, T015, T016 y T018 contra SQL Server real; Stripe es un doble.</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class PagosSqlServerPruebas(ContenedorSqlServer sql)
{
    private sealed record Sitio(string Cadena, Guid Ana, Guid Pedido, long Centavos, IServiceProvider Servicios, IAsyncDisposable F, PasarelaPagoFalsa Pasarela)
    {
        public async Task<T> En<T>(Func<IServiceProvider, Task<T>> accion)
        {
            using var a = Servicios.CreateScope();
            return await accion(a.ServiceProvider);
        }
    }

    private static ContextoBlackHellHeim Nuevo(string cadena) => new(new DbContextOptionsBuilder<ContextoBlackHellHeim>().UseSqlServer(cadena).Options);

    private async Task<Sitio> PrepararAsync()
    {
        var cadena = await sql.CrearBaseAsync();
        var ahora = DateTimeOffset.UtcNow;
        Guid ana, pedidoId;
        long centavos;
        await using (var c = Nuevo(cadena))
        {
            await c.Database.MigrateAsync();
            var producto = ProductoBase.Crear(71, "Playera", "T-SHIRT");
            var variante = Variante.Crear(producto, 7001, "Black", "#111111", "M", 10m);
            var arte = ArchivoArte.Crear("https://a.test/a.png", "a.png", "image/png", 10, 4500, 5400, new string('a', 64), ahora);
            var diseno = Diseno.Crear("Calavera", null, ahora);
            diseno.AsignarArte(arte, ahora);
            diseno.ReemplazarVariantes([variante], ahora);
            diseno.CambiarEstado(EstadoDiseno.Publicado, ahora);
            var usuaria = new Usuario { Id = Guid.NewGuid(), UserName = "ana", NormalizedUserName = "ANA", Email = "ana@blackhellheim.test" };
            var pedido = Pedido.Crear(usuaria.Id, "k1", new string('b', 64), [new(diseno.Id, variante.Id, 1, 100m)],
                new EnvioPedido("STANDARD", "Envío estándar", 5, 8, 50m), new DomicilioPedido("Ana", "5512345678", "Calle 1", "CDMX", "CDMX", "06600"), ahora);
            c.ProductosBase.Add(producto);
            c.Disenos.Add(diseno);
            c.Users.Add(usuaria);
            await c.SaveChangesAsync();
            c.Pedidos.Add(pedido);
            await c.SaveChangesAsync();
            (ana, pedidoId, centavos) = (usuaria.Id, pedido.Id, (long)(pedido.TotalMxn * 100));
        }

        var pasarela = new PasarelaPagoFalsa(TimeProvider.System);
        var tipoCambio = new ProveedorTipoCambioFalso { Tasa = new TasaProveedor(ServicioTipoCambio.Hoy(TimeProvider.System), 18m) };
        var f = FabricaApiPruebas.Con(cadena).WithWebHostBuilder(b =>
        {
            b.UseSetting("Stripe:ClaveSecreta", "clave-de-relleno");
            b.UseSetting("Stripe:UrlExito", "https://web.test/exito");
            b.UseSetting("Stripe:UrlCancelacion", "https://web.test/cancelado");
            b.ConfigureServices(s =>
            {
                s.Replace(ServiceDescriptor.Singleton<IProveedorTipoCambio>(tipoCambio));
                s.Replace(ServiceDescriptor.Singleton<IProveedorImpresion>(new ProveedorEnviosFalso()));
                s.Replace(ServiceDescriptor.Singleton<IPasarelaPago>(pasarela));
            });
        });
        return new Sitio(cadena, ana, pedidoId, centavos, f.Services, f, pasarela);
    }

    private static Task<BlackHellHeim.Aplicacion.Comun.CasosDeUso.ResultadoCasoDeUso<SesionPagoDto>> Pagar(Sitio s) =>
        s.En(async p => await p.GetRequiredService<ISender>().Send(new IniciarPagoComando(s.Ana, s.Pedido)));

    private static string Cuerpo(string evento, string sesion, long monto) => JsonSerializer.Serialize(new
    {
        id = evento, type = "checkout.session.completed",
        data = new { @object = new { id = sesion, payment_status = "paid", amount_total = monto, currency = "mxn", payment_intent = "pi_" + sesion } }
    });

    /// <summary>Entrega como Stripe: reintenta mientras reciba error.</summary>
    private static async Task Entregar(Sitio s, string evento, string sesion, long monto)
    {
        for (var i = 0; i < 100; i++)
        {
            var r = await s.En(async p => await p.GetRequiredService<ISender>()
                .Send(new RecibirWebhookComando("stripe", evento, "checkout.session.completed", Cuerpo(evento, sesion, monto))));
            if (r.EsExito) return;
            await Task.Delay(50);
        }

        Assert.Fail("El evento nunca se aceptó.");
    }

    private Task<int> Contar(Sitio s, string tabla, string donde = "1=1") => sql.ConsultarEscalarAsync<int>(s.Cadena, $"SELECT COUNT(*) FROM dbo.{tabla} WHERE {donde}");

    private static async Task Ejecutar(string cadena, string texto)
    {
        await using var conexion = new SqlConnection(cadena);
        await conexion.OpenAsync();
        await using var cmd = conexion.CreateCommand();
        cmd.CommandText = texto;
        await cmd.ExecuteNonQueryAsync();
    }

    private const string Copia = "INSERT dbo.IntentosPago (Id, PedidoId, SesionStripeId, Url, Estado, MontoCentavos, CreadoUtc, ExpiraUtc, ActualizadoUtc) " +
                                 "SELECT NEWID(), PedidoId, {0}, Url, '{1}', MontoCentavos, CreadoUtc, ExpiraUtc, ActualizadoUtc FROM dbo.IntentosPago";

    [Fact]
    public async Task LaBaseImpideSesionesRepetidasYDosIntentosVigentes()
    {
        var s = await PrepararAsync();
        await using var _ = s.F;
        Assert.True((await Pagar(s)).EsExito);

        var repetida = await Assert.ThrowsAsync<SqlException>(() => Ejecutar(s.Cadena, string.Format(Copia, "SesionStripeId", "Fallido")));
        var vigente = await Assert.ThrowsAsync<SqlException>(() => Ejecutar(s.Cadena, string.Format(Copia, "'cs_otra'", "Pendiente")));

        Assert.Contains(repetida.Number, new[] { 2601, 2627 });
        Assert.Contains(vigente.Number, new[] { 2601, 2627 });
    }

    [Fact]
    public async Task UnaSesionVencidaSeExpiraYSeSustituyeEnLaMismaTransaccion()
    {
        var s = await PrepararAsync();
        await using var _ = s.F;
        await Pagar(s);
        await Ejecutar(s.Cadena, "UPDATE dbo.IntentosPago SET ExpiraUtc = DATEADD(day, -1, ExpiraUtc)");

        var r = await Pagar(s);

        Assert.Equal("https://checkout.stripe.test/2", r.Valor!.Url);
        Assert.Equal(1, await Contar(s, "IntentosPago", "Estado = 'Expirado'"));
        Assert.Equal(1, await Contar(s, "IntentosPago", "Estado = 'Creado'"));
    }

    [Fact]
    public async Task DosPagarSimultaneosDejanUnIntentoVigenteYLaMismaUrl()
    {
        for (var vuelta = 0; vuelta < 3; vuelta++)
        {
            var s = await PrepararAsync();
            await using var _ = s.F;

            var r = await Task.WhenAll(Enumerable.Range(0, 2 + vuelta * 3).Select(_ => Task.Run(() => Pagar(s))));

            Assert.All(r, x => Assert.True(x.EsExito, x.Error?.Mensaje));
            Assert.Single(r.Select(x => x.Valor!.Url).Distinct());
            Assert.Equal(1, await Contar(s, "IntentosPago"));
            Assert.Equal(1, await Contar(s, "IntentosPago i JOIN dbo.Pedidos p ON p.Id = i.PedidoId", "i.MontoCentavos = p.TotalMxn * 100"));
        }
    }

    [Fact]
    public async Task PagarYRecalcularALaVezNuncaDejaPagadoUnTotalDistintoDeLoCobrado()
    {
        for (var vuelta = 0; vuelta < 4; vuelta++)
        {
            var s = await PrepararAsync();
            await using var _ = s.F;

            await Task.WhenAll(
                Task.Run(() => s.En(async p => await p.GetRequiredService<ISender>()
                    .Send(new MarcarPedidoPagadoComando(s.Pedido, s.Centavos)))),
                Task.Run(() => s.En(async p => await p.GetRequiredService<ISender>().Send(new RecalcularPedidoPendienteComando(s.Pedido)))));

            Assert.Equal(0, await Contar(s, "Pedidos", $"Estado = 'Pagado' AND TotalMxn * 100 <> {s.Centavos}"));
        }
    }

    private sealed class RecalculoEnMedio(IRepositorioPedidos real, Func<Task> antes) : IRepositorioPedidos
    {
        private Func<Task>? _antes = antes;
        public Task<Pedido?> ObtenerAsync(Guid u, Guid p, CancellationToken c) => real.ObtenerAsync(u, p, c);
        public Task<Pedido?> ObtenerPorIdAsync(Guid p, CancellationToken c) => real.ObtenerPorIdAsync(p, c);
        public Task<(IReadOnlyList<Pedido> Pedidos, int Total)> ListarAsync(Guid u, int n, int t, CancellationToken c) => real.ListarAsync(u, n, t, c);
        public Task<Pedido?> ObtenerPorClaveAsync(Guid u, string k, CancellationToken c) => real.ObtenerPorClaveAsync(u, k, c);
        public Task<(IReadOnlyList<Pedido> Pedidos, int Total)> ListarTodosAsync(IReadOnlyCollection<EstadoPedido>? e, string? k, int n, int t, CancellationToken c) => real.ListarTodosAsync(e, k, n, t, c);
        public Task<IReadOnlyList<TotalPedidos>> TotalizarAsync(CancellationToken c) => real.TotalizarAsync(c);
        public Task<bool> CrearAsync(Pedido p, MensajeSalida m, CancellationToken c) => real.CrearAsync(p, m, c);

        public async Task<bool> GuardarAsync(Pedido p, MensajeSalida? m, CancellationToken c)
        {
            if (_antes is { } a) { _antes = null; await a(); }
            return await real.GuardarAsync(p, m, c);
        }
    }

    [Fact]
    public async Task UnRecalculoEntreLaComparacionYElGuardadoObligaACompararDeNuevo()
    {
        var s = await PrepararAsync();
        await using var _ = s.F;
        await Pagar(s);
        var sesion = await sql.ConsultarEscalarAsync<string>(s.Cadena, "SELECT SesionStripeId FROM dbo.IntentosPago");
        var cobrado = await sql.ConsultarEscalarAsync<long>(s.Cadena, "SELECT MontoCentavos FROM dbo.IntentosPago");

        var r = await s.En(async p =>
        {
            var pedidos = new RecalculoEnMedio(p.GetRequiredService<IRepositorioPedidos>(),
                () => Ejecutar(s.Cadena, "UPDATE dbo.Pedidos SET EnvioMxn = EnvioMxn + 1, TotalMxn = TotalMxn + 1"));
            var m = ActivatorUtilities.CreateInstance<ManejadorMarcarPedidoPagado>(p, (IRepositorioPedidos)pedidos);
            return await m.Handle(new(s.Pedido, cobrado, new CobroSesion(sesion, "mxn", "pi")), default);
        });

        Assert.Equal(ResultadoPago.ImporteDistinto, r.Valor!.Resultado);
        Assert.Equal(1, await Contar(s, "Pedidos", "Estado = 'PendientePago'"));
        Assert.Equal(0, await Contar(s, "MensajesSalida", "Tipo = 'pedido.pagado'"));
        Assert.Equal(1, await Contar(s, "IntentosPago", "Alerta = 'ImporteDistinto'"));
    }

    [Fact]
    public async Task VeinteEntregasParalelasDelMismoEventoDejanUnPedidoPagadoYUnMensaje()
    {
        var s = await PrepararAsync();
        await using var _ = s.F;
        await Pagar(s);
        var monto = await sql.ConsultarEscalarAsync<long>(s.Cadena, "SELECT MontoCentavos FROM dbo.IntentosPago");

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Entregar(s, "evt_1", "cs_test_1", monto))));

        Assert.Equal(1, await Contar(s, "Pedidos", "Estado = 'Pagado'"));
        Assert.Equal(1, await Contar(s, "MensajesSalida", "Tipo = 'pedido.pagado'"));
        Assert.Equal(1, await Contar(s, "IntentosPago", "Estado = 'Pagado' AND Alerta IS NULL"));
    }

    [Fact]
    public async Task DosSesionesPagadasALaVezDejanUnPagoYUnDuplicado()
    {
        var s = await PrepararAsync();
        await using var _ = s.F;
        await Pagar(s);
        await Ejecutar(s.Cadena, string.Format(Copia, "'cs_vieja'", "Expirado"));
        var monto = await sql.ConsultarEscalarAsync<long>(s.Cadena, "SELECT TOP 1 MontoCentavos FROM dbo.IntentosPago");

        await Task.WhenAll(Task.Run(() => Entregar(s, "evt_a", "cs_test_1", monto)), Task.Run(() => Entregar(s, "evt_b", "cs_vieja", monto)));

        Assert.Equal(1, await Contar(s, "MensajesSalida", "Tipo = 'pedido.pagado'"));
        Assert.Equal(1, await Contar(s, "IntentosPago", "Estado = 'Pagado' AND Alerta IS NULL"));
        Assert.Equal(1, await Contar(s, "IntentosPago", "Estado = 'Pagado' AND Alerta = 'PagoDuplicado' AND PaymentIntentId IS NOT NULL"));
    }

    [Fact]
    public async Task UnFalloAlEscribirElMensajeNoDejaNadaAMediasYElReintentoCompleta()
    {
        var s = await PrepararAsync();
        await using var _ = s.F;
        await Pagar(s);
        var monto = await sql.ConsultarEscalarAsync<long>(s.Cadena, "SELECT MontoCentavos FROM dbo.IntentosPago");
        await Ejecutar(s.Cadena, "CREATE TRIGGER dbo.TR_Falla ON dbo.MensajesSalida INSTEAD OF INSERT AS THROW 50001, 'fallo simulado', 1;");

        var r = await s.En(async p => await p.GetRequiredService<ISender>()
            .Send(new RecibirWebhookComando("stripe", "evt_1", "checkout.session.completed", Cuerpo("evt_1", "cs_test_1", monto))));

        Assert.False(r.EsExito);
        Assert.Equal(1, await Contar(s, "Pedidos", "Estado = 'PendientePago'"));
        Assert.Equal(1, await Contar(s, "IntentosPago", "Estado = 'Creado'"));

        await Ejecutar(s.Cadena, "DROP TRIGGER dbo.TR_Falla");
        await Entregar(s, "evt_1", "cs_test_1", monto);
        Assert.Equal(1, await Contar(s, "Pedidos", "Estado = 'Pagado'"));
        Assert.Equal(1, await Contar(s, "IntentosPago", "Estado = 'Pagado'"));
    }
}
