using BlackHellHeim.Dominio.Notificaciones;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Notificaciones;
using Xunit;

namespace BlackHellHeim.Pruebas.Notificaciones;

public class NotificacionesDominioPruebas
{
    [Theory]
    [InlineData(EstadoPedido.Pagado)]
    [InlineData(EstadoPedido.EnProduccion)]
    [InlineData(EstadoPedido.Enviado)]
    [InlineData(EstadoPedido.Entregado)]
    [InlineData(EstadoPedido.Cancelado)]
    [InlineData(EstadoPedido.Reembolsado)]
    public void CadaEstadoAvisaEnTextoPlano(EstadoPedido estado)
    {
        var n = Notificacion.DePedido(Guid.NewGuid(), Guid.NewGuid(), estado, DateTimeOffset.UtcNow)!;

        Assert.Equal(estado.ToString(), n.Tipo);
        Assert.InRange(n.Titulo.Length, 1, Notificacion.MaxTitulo);
        Assert.InRange(n.Texto.Length, 1, Notificacion.MaxTexto);
        Assert.DoesNotContain("<", n.Titulo + n.Texto);
    }

    [Fact]
    public void PendienteDePagoNoAvisa() =>
        Assert.Null(Notificacion.DePedido(Guid.NewGuid(), Guid.NewGuid(), EstadoPedido.PendientePago, DateTimeOffset.UtcNow));

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("https://db5p.notify.windows.com/w/?token=abc", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]
    [InlineData("https://fcm.googleapis.com:8443/abc", false)]
    [InlineData("https://u:c@fcm.googleapis.com/abc", false)]
    [InlineData("https://fcm.googleapis.com.atacante.test/abc", false)]
    [InlineData("https://atacantepush.apple.com/abc", false)]
    [InlineData("https://127.0.0.1/abc", false)]
    [InlineData("https://169.254.169.254/latest", false)]
    [InlineData("no es una url", false)]
    [InlineData(null, false)]
    public void SoloSeAceptanServiciosDePushConocidos(string? endpoint, bool valido) =>
        Assert.Equal(valido, SuscripcionPush.EndpointValido(endpoint));

    [Theory]
    [InlineData(false, true, "mailto:a@b.test", false)]
    [InlineData(true, false, "mailto:a@b.test", false)]
    [InlineData(true, true, "no-es-asunto", false)]
    [InlineData(true, true, "mailto:a@b.test", true)]
    [InlineData(true, true, "https://blackhellheim.test", true)]
    public void ElPushSoloSeActivaConConfiguracionCompleta(bool activo, bool conClaves, string asunto, bool esperado)
    {
        var (publica, privada) = ClavesPrueba.Vapid();
        var o = new OpcionesNotificaciones
        {
            PushActivo = activo,
            Vapid = new() { ClavePublica = conClaves ? publica : null, ClavePrivada = conClaves ? privada : null, Asunto = asunto }
        };

        Assert.Equal(esperado, o.Disponible);
    }
}
