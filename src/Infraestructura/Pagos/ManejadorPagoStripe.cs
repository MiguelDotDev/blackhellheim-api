using System.Text.Json;
using BlackHellHeim.Aplicacion.Pagos;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Webhooks;
using BlackHellHeim.Dominio.Pagos;
using Microsoft.Extensions.Logging;

namespace BlackHellHeim.Infraestructura.Pagos;

/// <summary>
/// Consume los eventos de Checkout. Los fallos temporales salen como excepción (500, Stripe reintenta);
/// los casos definitivos quedan como alerta o aviso y se aceptan.
/// La forma del evento sale de la documentación. La prueba real con tarjeta (2026-12-03) se procesó bien; no se confirmó
/// el tipo exacto del evento, ni OXXO, expiración, pago fallido o reentrega (research.md).
/// </summary>
public sealed class ManejadorPagoStripe(
    IRepositorioPagos pagos, ManejadorMarcarPedidoPagado marcar, TimeProvider reloj, ILogger<ManejadorPagoStripe> registro) : IManejadorEventoProveedor
{
    private const string Completada = "checkout.session.completed";
    private const string Exito = "checkout.session.async_payment_succeeded";
    private const string Fallo = "checkout.session.async_payment_failed";
    private const string Expiro = "checkout.session.expired";

    public string Proveedor => "stripe";

    public IReadOnlyCollection<string> Tipos { get; } = [Completada, Exito, Fallo, Expiro];

    public async Task ManejarAsync(EventoRecibido evento, CancellationToken cancelacion)
    {
        using var doc = JsonDocument.Parse(evento.Cuerpo);
        var sesion = Hijo(Hijo(doc.RootElement, "data"), "object");
        var id = Texto(sesion, "id") ?? "";
        var intento = id.Length is 0 or > 100 ? null : await pagos.ObtenerPorSesionAsync(id, cancelacion);
        if (intento is null)
        {
            registro.LogWarning("Evento stripe/{Evento} de una sesión sin intento; client_reference_id «{Referencia}». Sin efectos.",
                evento.IdExterno, Texto(sesion, "client_reference_id"));
            return;
        }

        var estadoPago = Texto(sesion, "payment_status");
        if (evento.Tipo == Exito || (evento.Tipo == Completada && estadoPago == "paid"))
        {
            long? monto = Hijo(sesion, "amount_total") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out var v) ? v : null;
            var r = await marcar.Handle(new MarcarPedidoPagadoComando(intento.PedidoId, monto,
                new CobroSesion(id, Texto(sesion, "currency"), Texto(sesion, "payment_intent"))), cancelacion);
            if (!r.EsExito) throw new InvalidOperationException("No se pudo aplicar el cobro: " + r.Error!.Codigo);
            if (r.Valor!.Resultado != ResultadoPago.Marcado)
                registro.LogWarning("Cobro de la sesión {Sesion} sin aplicar al pedido {Pedido}: {Resultado}. Revisar IntentosPago.Alerta.", id, intento.PedidoId, r.Valor.Resultado);
        }
        else if (evento.Tipo == Completada && estadoPago == "unpaid")
            await Cambiar(id, i => i.MarcarPendiente("oxxo", reloj.GetUtcNow()), evento, cancelacion); // oxxo es el único método diferido habilitado
        else if (evento.Tipo == Fallo)
            await Cambiar(id, i => i.MarcarFallido(reloj.GetUtcNow()), evento, cancelacion);
        else if (evento.Tipo == Expiro)
            await Cambiar(id, i => i.Expirar(reloj.GetUtcNow()), evento, cancelacion);
        else
            registro.LogWarning("Evento stripe/{Evento} con payment_status «{Estado}» no esperado. Sin efectos.", evento.IdExterno, estadoPago);
    }

    private async Task Cambiar(string sesion, Func<IntentoPago, bool> cambio, EventoRecibido evento, CancellationToken cancelacion)
    {
        for (var vuelta = 0; vuelta < 3; vuelta++)
        {
            var intento = await pagos.ObtenerPorSesionAsync(sesion, cancelacion);
            if (intento is null) return;
            if (!cambio(intento))
            {
                registro.LogWarning("Evento stripe/{Evento} ({Tipo}) sobre un intento {Estado}: sin cambios.", evento.IdExterno, evento.Tipo, intento.Estado);
                return;
            }

            if (await pagos.GuardarAsync(intento, cancelacion)) return;
        }

        throw new InvalidOperationException("El intento de pago cambió al mismo tiempo.");
    }

    private static JsonElement Hijo(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) ? v : default;

    private static string? Texto(JsonElement e, string n) => Hijo(e, n) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
}
