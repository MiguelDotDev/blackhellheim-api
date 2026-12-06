using System.Buffers.Text;
using System.Security.Cryptography;

namespace BlackHellHeim.Pruebas.Notificaciones;

/// <summary>Claves generadas al vuelo: ninguna se versiona.</summary>
internal static class ClavesPrueba
{
    public static (string Publica, string Privada) Vapid()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ec.ExportParameters(true);
        return (Base64Url.EncodeToString([4, .. p.Q.X!, .. p.Q.Y!]), Base64Url.EncodeToString(p.D!));
    }

    public static string Auth() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
}
