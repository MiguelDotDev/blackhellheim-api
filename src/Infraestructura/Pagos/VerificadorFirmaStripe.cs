using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BlackHellHeim.Infraestructura.Pagos;

public static class VerificadorFirmaStripe
{
    public static readonly TimeSpan Tolerancia = TimeSpan.FromMinutes(5);

    /// <summary>Cabecera <c>Stripe-Signature</c>: <c>t=…,v1=…</c>; HMAC-SHA256 de <c>t.cuerpo</c> crudo con el secreto como texto.</summary>
    public static bool EsValida(string secreto, ReadOnlySpan<byte> cuerpo, string? cabecera, DateTimeOffset ahora)
    {
        if (string.IsNullOrEmpty(secreto) || string.IsNullOrWhiteSpace(cabecera)) return false;
        var partes = cabecera.Split(',', StringSplitOptions.TrimEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToList();
        var marca = partes.FirstOrDefault(p => p[0] == "t")?[1];
        if (!long.TryParse(marca, NumberStyles.None, CultureInfo.InvariantCulture, out var t)) return false;
        var segundos = ahora.ToUnixTimeSeconds();
        var margen = (long)Tolerancia.TotalSeconds;
        if (t < segundos - margen || t > segundos + margen) return false;

        byte[] firmado = [.. Encoding.UTF8.GetBytes(marca + "."), .. cuerpo];
        var esperada = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), firmado);
        var valida = false;
        Span<byte> recibida = stackalloc byte[32];
        foreach (var p in partes.Where(p => p[0] == "v1" && p[1].Length == 64))
        {
            if (Convert.FromHexString(p[1], recibida, out _, out _) == System.Buffers.OperationStatus.Done)
                valida |= CryptographicOperations.FixedTimeEquals(esperada, recibida);
        }

        return valida;
    }
}
