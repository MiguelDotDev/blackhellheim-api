using System.Globalization;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Webhooks;
using BlackHellHeim.Dominio.Pedidos;
using Microsoft.Extensions.Logging;

namespace BlackHellHeim.Infraestructura.Pedidos;

/// <summary>
/// HU-32: evento <c>shipment_sent</c> de Printful v2 (https://developers.printful.com/docs/v2-beta/, «Webhook v2»).
/// Pedido por <c>data.order.external_id</c> (HU-30: id del pedido sin guiones); paquete por <c>data.shipment.id</c>.
/// Reejecutable: HU-22 lo repite si falla, y registrar el mismo paquete es un no-op.
/// </summary>
public sealed class ManejadorEnvioPrintful(IRepositorioPedidos pedidos, TimeProvider reloj, ILogger<ManejadorEnvioPrintful> registro)
    : IManejadorEventoProveedor
{
    private const int Intentos = 3;

    public string Proveedor => "printful";

    public IReadOnlyCollection<string> Tipos { get; } = ["shipment_sent"];

    public async Task ManejarAsync(EventoRecibido evento, CancellationToken cancelacion)
    {
        var resultado = await ProcesarAsync(evento, cancelacion);
        // Nunca guía, URL ni domicilio: solo tipo, id del evento y resultado.
        registro.LogInformation("Webhook printful {Tipo} {IdEvento}: {Resultado}.", evento.Tipo, evento.IdExterno, resultado);
    }

    private async Task<string> ProcesarAsync(EventoRecibido evento, CancellationToken cancelacion)
    {
        if (Leer(evento.Cuerpo, reloj.GetUtcNow()) is not var (pedidoId, envio)) return "CargaNoReconocida";

        for (var vuelta = 0; vuelta < Intentos; vuelta++)
        {
            if (await pedidos.ObtenerPorIdAsync(pedidoId, cancelacion) is not { } pedido) return "PedidoDesconocido";
            var resultado = pedido.RegistrarEnvio(envio, reloj.GetUtcNow());
            if (resultado != ResultadoEnvio.Registrado) return resultado.ToString();
            // Estado es token de concurrencia: si otro evento lo cambió antes, se relee y se repite.
            if (await pedidos.GuardarAsync(pedido, null, cancelacion)) return resultado.ToString();
        }

        // Si lanza, HU-22 marca el evento Fallido y responde 500 para que Printful reintente.
        throw new InvalidOperationException("El pedido cambió al mismo tiempo en cada intento.");
    }

    internal static (Guid PedidoId, DatosEnvio Envio)? Leer(string cuerpo, DateTimeOffset ahora)
    {
        try
        {
            using var doc = JsonDocument.Parse(cuerpo);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("shipment", out var s) || s.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("order", out var o) || o.ValueKind != JsonValueKind.Object) return null;
            if (Texto(o, "external_id") is not { } externo || !Guid.TryParseExact(externo, "N", out var pedidoId)) return null;
            if (Texto(s, "id") is not { Length: > 0 and <= 64 } envioId) return null;
            // shipped_at, si no ship_date (solo fecha), si no la recepción. «carrier» no está en el webhook v2: solo si llegara.
            var enviado = Fecha(Texto(s, "shipped_at")) ?? Fecha(Texto(s, "ship_date")) ?? ahora;
            return (pedidoId, new DatosEnvio(envioId, Texto(s, "carrier"), Texto(s, "tracking_number"), Texto(s, "tracking_url"), enviado));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Texto(JsonElement e, string campo) => e.TryGetProperty(campo, out var v)
        ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
        : null;

    private static DateTimeOffset? Fecha(string? t) =>
        DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var f) ? f : null;
}
