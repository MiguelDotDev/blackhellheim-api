using BlackHellHeim.Dominio.Pedidos;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>HU-32: el pedido registra envíos (seguimiento por paquete) sin retroceder nunca de estado.</summary>
public class EnvioDominioPruebas
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private static Pedido En(EstadoPedido estado)
    {
        var p = Pedido.Crear(Guid.NewGuid(), "k", new string('a', 64), [new(Guid.NewGuid(), Guid.NewGuid(), 1, 200m)],
            new EnvioPedido("STANDARD", "Estándar", 6, 8, 99m), new DomicilioPedido("Ana", "5512345678", "Calle 1", "CDMX", "CDMX", "06600"), Ahora);
        AdminPedidosPruebas.Avanzar(p, estado);
        Assert.Equal(estado, p.Estado);
        return p;
    }

    private static DatosEnvio Datos(string id = "100", string? url = "https://tracking.test/abc") => new(id, "DHL", "GUIA-1", url, Ahora);

    [Theory]
    [InlineData(EstadoPedido.Pagado)]
    [InlineData(EstadoPedido.EnProduccion)]
    public void DesdePagadoOEnProduccionPasaAEnviadoYGuardaElSeguimiento(EstadoPedido desde)
    {
        var p = En(desde);

        Assert.Equal(ResultadoEnvio.Registrado, p.RegistrarEnvio(Datos(), Ahora));

        Assert.Equal(EstadoPedido.Enviado, p.Estado);
        var s = Assert.Single(p.Seguimientos);
        Assert.Equal(("100", "DHL", "GUIA-1", "https://tracking.test/abc", Ahora), (s.EnvioIdExterno, s.Transportista, s.Numero, s.UrlRastreo, s.EnviadoUtc));
    }

    [Fact]
    public void ElMismoEnvioDosVecesEsRepetidoYNoCambiaNada()
    {
        var p = En(EstadoPedido.EnProduccion);
        p.RegistrarEnvio(Datos(), Ahora);

        Assert.Equal(ResultadoEnvio.Repetido, p.RegistrarEnvio(Datos() with { Numero = "OTRA" }, Ahora.AddHours(1)));

        Assert.Equal("GUIA-1", Assert.Single(p.Seguimientos).Numero);
    }

    [Theory]
    [InlineData(EstadoPedido.Enviado)]
    [InlineData(EstadoPedido.Entregado)]
    public void UnSegundoPaqueteAgregaSeguimientoSinMoverElEstado(EstadoPedido estado)
    {
        var p = En(estado);

        Assert.Equal(ResultadoEnvio.Registrado, p.RegistrarEnvio(Datos("200"), Ahora));

        Assert.Equal(estado, p.Estado);
        Assert.Single(p.Seguimientos);
    }

    [Theory]
    [InlineData(EstadoPedido.PendientePago)]
    [InlineData(EstadoPedido.Cancelado)]
    [InlineData(EstadoPedido.Reembolsado)]
    public void UnPedidoSinCobroVigenteIgnoraElEnvio(EstadoPedido estado)
    {
        var p = En(estado);

        Assert.Equal(ResultadoEnvio.Ignorado, p.RegistrarEnvio(Datos(), Ahora));

        Assert.Equal(estado, p.Estado);
        Assert.Empty(p.Seguimientos);
    }

    [Theory]
    [InlineData("https://tracking.test/a?x=1", "https://tracking.test/a?x=1")]
    [InlineData("http://tracking.test/a", null)]
    [InlineData("https://user:pass@tracking.test/a", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/relativa", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void LaUrlDeRastreoSoloSeGuardaSiEsHttpsSinCredenciales(string? url, string? esperada)
    {
        var p = En(EstadoPedido.Pagado);

        p.RegistrarEnvio(Datos(url: url), Ahora);

        Assert.Equal(esperada, p.Seguimientos.Single().UrlRastreo);
        Assert.Equal(EstadoPedido.Enviado, p.Estado); // descartar la URL no impide el envío
    }

    [Fact]
    public void LosCamposDemasiadoLargosSeDescartanSinRomperElEnvio()
    {
        var p = En(EstadoPedido.Pagado);

        p.RegistrarEnvio(new DatosEnvio("1", new string('x', 101), new string('9', 101), "https://t.test/" + new string('a', 500), Ahora), Ahora);

        var s = p.Seguimientos.Single();
        Assert.Equal((null, null, null), (s.Transportista, s.Numero, s.UrlRastreo));
    }
}
