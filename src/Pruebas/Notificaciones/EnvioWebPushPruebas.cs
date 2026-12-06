using System.Net;
using BlackHellHeim.Aplicacion.Notificaciones;
using BlackHellHeim.Infraestructura.Notificaciones;
using Xunit;

namespace BlackHellHeim.Pruebas.Notificaciones;

/// <summary>El adaptador real cifra y firma; solo la red es un doble.</summary>
public class EnvioWebPushPruebas
{
    private sealed class Servicio(HttpStatusCode estado) : HttpMessageHandler
    {
        public HttpRequestMessage? Peticion;
        public byte[] Cuerpo = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage peticion, CancellationToken cancelacion)
        {
            Peticion = peticion;
            Cuerpo = await peticion.Content!.ReadAsByteArrayAsync(cancelacion);
            return new HttpResponseMessage(estado);
        }
    }

    private static async Task<(ResultadoPush, Servicio)> Enviar(HttpStatusCode estado)
    {
        var (publica, privada) = ClavesPrueba.Vapid();
        var opciones = new OpcionesNotificaciones
        {
            PushActivo = true, Vapid = new() { ClavePublica = publica, ClavePrivada = privada, Asunto = "mailto:pruebas@blackhellheim.test" }
        };
        var servicio = new Servicio(estado);
        var envio = new EnvioWebPush(new HttpClient(servicio), opciones);
        var r = await envio.EnviarAsync(new DestinoPush("https://fcm.googleapis.com/fcm/send/abc", ClavesPrueba.Vapid().Publica, ClavesPrueba.Auth()),
            "{\"titulo\":\"texto-en-claro\"}", CancellationToken.None);
        return (r, servicio);
    }

    [Fact]
    public async Task EnviaCifradoYFirmadoConVapid()
    {
        var (r, s) = await Enviar(HttpStatusCode.Created);

        Assert.Equal(ResultadoPush.Enviado, r);
        Assert.Contains("aes128gcm", s.Peticion!.Content!.Headers.ContentEncoding);
        Assert.NotNull(s.Peticion.Headers.Authorization);
        Assert.True(s.Peticion.Headers.Contains("TTL"));
        Assert.DoesNotContain("texto-en-claro", System.Text.Encoding.UTF8.GetString(s.Cuerpo));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task UnaSuscripcionCaducadaSeInforma(HttpStatusCode estado) => Assert.Equal(ResultadoPush.Caducada, (await Enviar(estado)).Item1);

    [Fact]
    public async Task OtroFalloEsExcepcion() => await Assert.ThrowsAnyAsync<Exception>(() => Enviar(HttpStatusCode.InternalServerError));
}
