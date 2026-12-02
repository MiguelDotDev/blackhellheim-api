using BlackHellHeim.Dominio.Pagos;
using Xunit;

namespace BlackHellHeim.Pruebas.Pagos;

/// <summary>T004: transiciones del intento de pago.</summary>
public class PagosDominioPruebas
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static IntentoPago Nuevo() => IntentoPago.Crear(Guid.NewGuid(), "cs_1", "https://c.test/1", 57900, Ahora.AddHours(23), Ahora);

    private static IntentoPago En(EstadoIntento estado)
    {
        var i = Nuevo();
        if (estado == EstadoIntento.Pendiente) i.MarcarPendiente("oxxo", Ahora);
        if (estado == EstadoIntento.Pagado) i.RegistrarCobro(57900, "mxn", "pi_1", null, Ahora);
        if (estado == EstadoIntento.Fallido) i.MarcarFallido(Ahora);
        if (estado == EstadoIntento.Expirado) i.Expirar(Ahora);
        return i;
    }

    [Fact]
    public void NaceCreadoYSoloSeReutilizaMientrasNoVenza()
    {
        var i = Nuevo();
        Assert.Equal(EstadoIntento.Creado, i.Estado);
        Assert.True(i.Reutilizable(Ahora.AddHours(22)));
        Assert.False(i.Reutilizable(Ahora.AddHours(23)));
        Assert.False(En(EstadoIntento.Pendiente).Reutilizable(Ahora));
    }

    [Theory]
    [InlineData(EstadoIntento.Creado, true, true, true)]
    [InlineData(EstadoIntento.Pendiente, false, true, true)]
    [InlineData(EstadoIntento.Pagado, false, false, false)]
    [InlineData(EstadoIntento.Fallido, false, false, false)]
    [InlineData(EstadoIntento.Expirado, false, false, false)]
    public void SoloLosEstadosVigentesCambianSinEvidenciaDeCobro(EstadoIntento desde, bool pendiente, bool fallido, bool expirado)
    {
        Assert.Equal(pendiente, En(desde).MarcarPendiente("oxxo", Ahora));
        Assert.Equal(fallido, En(desde).MarcarFallido(Ahora));
        Assert.Equal(expirado, En(desde).Expirar(Ahora));
    }

    [Theory]
    [InlineData(EstadoIntento.Creado)]
    [InlineData(EstadoIntento.Pendiente)]
    [InlineData(EstadoIntento.Fallido)]
    [InlineData(EstadoIntento.Expirado)]
    public void UnCobroSeRegistraDesdeCualquierEstadoNoPagado(EstadoIntento desde)
    {
        var i = En(desde);
        Assert.True(i.RegistrarCobro(100, "usd", "pi_9", AlertaPago.ImporteDistinto, Ahora));
        Assert.Equal((EstadoIntento.Pagado, AlertaPago.ImporteDistinto, 100L, "usd", "pi_9"),
            (i.Estado, i.Alerta!.Value, i.MontoCobradoCentavos!.Value, i.MonedaCobrada, i.PaymentIntentId));
        Assert.False(i.RegistrarCobro(1, "mxn", "pi_otro", null, Ahora));
        Assert.Equal("pi_9", i.PaymentIntentId);
    }
}
