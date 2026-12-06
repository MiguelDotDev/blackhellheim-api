using System.Buffers.Text;
using System.Net;
using BlackHellHeim.Aplicacion.Notificaciones;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;

namespace BlackHellHeim.Infraestructura.Notificaciones;

/// <summary>Sección <c>Notificaciones</c>. Apagado por omisión; las claves llegan solo por configuración o secretos.</summary>
public sealed class OpcionesNotificaciones
{
    public bool PushActivo { get; set; }
    public OpcionesVapid Vapid { get; set; } = new();

    /// <summary>true solo si está encendido y la configuración sirve para firmar.</summary>
    public bool Disponible => PushActivo && Mide(Vapid.ClavePublica, 65) && Mide(Vapid.ClavePrivada, 32)
        && Vapid.Asunto is { } a && (a.StartsWith("mailto:", StringComparison.Ordinal) || a.StartsWith("https://", StringComparison.Ordinal));

    private static bool Mide(string? clave, int bytes) => clave is not null && Base64Url.IsValid(clave, out var n) && n == bytes;
}

public sealed class OpcionesVapid
{
    public string? ClavePublica { get; set; }
    public string? ClavePrivada { get; set; }
    public string? Asunto { get; set; }
}

public sealed class EnvioWebPush(HttpClient http, OpcionesNotificaciones opciones) : IEnvioNotificaciones
{
    private const int VidaSegundos = 24 * 60 * 60;

    public async Task<ResultadoPush> EnviarAsync(DestinoPush destino, string carga, CancellationToken cancelacion)
    {
        using var firma = new VapidAuthentication(opciones.Vapid.ClavePublica, opciones.Vapid.ClavePrivada) { Subject = opciones.Vapid.Asunto };
        var cliente = new PushServiceClient(http) { AutoRetryAfter = false };
        var suscripcion = new PushSubscription { Endpoint = destino.Endpoint };
        suscripcion.SetKey(PushEncryptionKeyName.P256DH, destino.P256dh);
        suscripcion.SetKey(PushEncryptionKeyName.Auth, destino.Auth);
        try
        {
            await cliente.RequestPushMessageDeliveryAsync(suscripcion, new PushMessage(carga) { TimeToLive = VidaSegundos }, firma, cancelacion);
            return ResultadoPush.Enviado;
        }
        catch (PushServiceClientException e) when (e.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return ResultadoPush.Caducada;
        }
    }
}
