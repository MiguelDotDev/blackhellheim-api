using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Infraestructura.Pedidos;
using BlackHellHeim.Aplicacion.Webhooks;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>HU-32: manejador del evento <c>shipment_sent</c> de Printful (v2) con repositorio en memoria.</summary>
public class EnvioPrintfulPruebas
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private sealed class RegistroCapturado : ILogger<ManejadorEnvioPrintful>
    {
        public List<string> Mensajes { get; } = [];
        public IDisposable? BeginScope<TState>(TState estado) where TState : notnull => null;
        public bool IsEnabled(LogLevel nivel) => true;
        public void Log<TState>(LogLevel nivel, EventId id, TState estado, Exception? e, Func<TState, Exception?, string> f) => Mensajes.Add(f(estado, e));
    }

    private readonly RepositorioPedidosEnMemoria _repo = new();
    private readonly RegistroCapturado _registro = new();

    private ManejadorEnvioPrintful Manejador() => new(_repo, new RelojFalso(Ahora), _registro);

    private Pedido Sembrar(EstadoPedido estado)
    {
        var p = Pedido.Crear(Guid.NewGuid(), "k", new string('a', 64), [new(Guid.NewGuid(), Guid.NewGuid(), 1, 200m)],
            new EnvioPedido("STANDARD", "Estándar", 6, 8, 99m), new DomicilioPedido("Destinataria Secreta", "5512345678", "Calle Secreta 1", "CDMX", "CDMX", "06600"), Ahora);
        AdminPedidosPruebas.Avanzar(p, estado);
        _repo.Pedidos.Add(p);
        return p;
    }

    private static string Cuerpo(string externalId, string envio = "555", string? url = "https://tracking.test/x", string guia = "GUIA-99", string? shippedAt = "2026-12-05T18:00:00Z") =>
        $$$"""
        {"type":"shipment_sent","occurred_at":"2026-12-05T18:00:01Z","retries":0,"store_id":1,
         "data":{"shipment":{"id":{{{envio}}},"status":"shipped","tracking_number":"{{{guia}}}","tracking_url":{{{(url is null ? "null" : $"\"{url}\"")}}},
         "ship_date":"2026-12-05","shipped_at":{{{(shippedAt is null ? "null" : $"\"{shippedAt}\"")}}},"reshipment":false},
         "order":{"id":1,"external_id":"{{{externalId}}}","status":"fulfilled"} } }
        """;

    private static EventoRecibido Evento(string cuerpo) => new(Guid.NewGuid(), "printful", "shipment_sent|555|x", "shipment_sent", cuerpo);

    [Fact]
    public async Task ElEventoMarcaEnviadoYGuardaGuiaUrlYFechaDeEnvio()
    {
        var p = Sembrar(EstadoPedido.Pagado);

        await Manejador().ManejarAsync(Evento(Cuerpo(p.Id.ToString("N"))), default);

        Assert.Equal(EstadoPedido.Enviado, p.Estado);
        var s = Assert.Single(p.Seguimientos);
        Assert.Equal(("555", "GUIA-99", "https://tracking.test/x", new DateTimeOffset(2026, 12, 5, 18, 0, 0, TimeSpan.Zero)), (s.EnvioIdExterno, s.Numero, s.UrlRastreo, s.EnviadoUtc));
    }

    [Fact]
    public async Task SinShippedAtUsaShipDateYSinNingunaLaHoraDeRecepcion()
    {
        var a = Sembrar(EstadoPedido.Pagado);
        var b = Sembrar(EstadoPedido.Pagado);

        await Manejador().ManejarAsync(Evento(Cuerpo(a.Id.ToString("N"), shippedAt: null)), default);
        await Manejador().ManejarAsync(Evento(Cuerpo(b.Id.ToString("N"), shippedAt: null).Replace("\"ship_date\":\"2026-12-05\"", "\"ship_date\":null")), default);

        Assert.Equal(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero), a.Seguimientos.Single().EnviadoUtc);
        Assert.Equal(Ahora, b.Seguimientos.Single().EnviadoUtc);
    }

    [Fact]
    public async Task UnaReentregaNoDuplicaNiCambiaNada()
    {
        var p = Sembrar(EstadoPedido.EnProduccion);

        await Manejador().ManejarAsync(Evento(Cuerpo(p.Id.ToString("N"))), default);
        await Manejador().ManejarAsync(Evento(Cuerpo(p.Id.ToString("N"), guia: "OTRA")), default);

        Assert.Equal("GUIA-99", Assert.Single(p.Seguimientos).Numero);
    }

    [Fact]
    public async Task PedidoDesconocidoOExternalIdAjenoSeAceptanSinHacerNada()
    {
        var p = Sembrar(EstadoPedido.Pagado);
        var m = Manejador();

        await m.ManejarAsync(Evento(Cuerpo(Guid.NewGuid().ToString("N"))), default);
        await m.ManejarAsync(Evento(Cuerpo("orden-de-otra-tienda")), default);
        await m.ManejarAsync(Evento("{\"type\":\"shipment_sent\",\"data\":{}}"), default);
        await m.ManejarAsync(Evento("no es json"), default);

        Assert.Equal(EstadoPedido.Pagado, p.Estado);
        Assert.Empty(p.Seguimientos);
    }

    [Fact]
    public async Task UnPedidoEntregadoNoRetrocede()
    {
        var p = Sembrar(EstadoPedido.Entregado);

        await Manejador().ManejarAsync(Evento(Cuerpo(p.Id.ToString("N"))), default);

        Assert.Equal(EstadoPedido.Entregado, p.Estado);
    }

    [Fact]
    public async Task UnaUrlNoHttpsSeDescartaPeroElPedidoSeEnvia()
    {
        var p = Sembrar(EstadoPedido.Pagado);

        await Manejador().ManejarAsync(Evento(Cuerpo(p.Id.ToString("N"), url: "http://inseguro.test/x")), default);

        Assert.Null(p.Seguimientos.Single().UrlRastreo);
        Assert.Equal(EstadoPedido.Enviado, p.Estado);
    }

    [Fact]
    public async Task UnConflictoDeConcurrenciaSeReintenta()
    {
        var p = Sembrar(EstadoPedido.Pagado);
        _repo.ConflictosPendientes = 1;
        await Manejador().ManejarAsync(Evento(Cuerpo(p.Id.ToString("N"))), default);
        Assert.Single(p.Seguimientos);
    }

    [Fact]
    public async Task ElRegistroTraeTipoIdYResultadoSinGuiaUrlNiDatosPersonales()
    {
        var p = Sembrar(EstadoPedido.Pagado);
        await Manejador().ManejarAsync(Evento(Cuerpo(p.Id.ToString("N"))), default);
        await Manejador().ManejarAsync(Evento(Cuerpo(Guid.NewGuid().ToString("N"))), default);

        var todo = string.Join("\n", _registro.Mensajes);
        Assert.Contains("shipment_sent", todo);
        Assert.Contains("shipment_sent|555|x", todo);
        Assert.Contains("Registrado", todo);
        Assert.Contains("PedidoDesconocido", todo);
        foreach (var secreto in new[] { "GUIA-99", "tracking.test", "Destinataria Secreta", "Calle Secreta", "5512345678" })
            Assert.DoesNotContain(secreto, todo);
    }
}
