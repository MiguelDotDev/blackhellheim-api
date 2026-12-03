using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Pagos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlackHellHeim.Infraestructura.Pagos;

public sealed class PasarelaPagoStripe(
    HttpClient http, IOptions<OpcionesStripe> opciones, TimeProvider reloj, IContextoEjecucion contexto, ILogger<PasarelaPagoStripe> registro) : IPasarelaPago
{
    private const string Url = "https://api.stripe.com/v1/checkout/sessions";

    public async Task<SesionPago> CrearSesionAsync(SolicitudSesionPago s, CancellationToken cancelacion)
    {
        var o = opciones.Value;
        var pedido = s.PedidoId.ToString();
        var campos = new Dictionary<string, string>
        {
            ["mode"] = "payment",
            ["line_items[0][quantity]"] = "1",
            ["line_items[0][price_data][currency]"] = "mxn",
            ["line_items[0][price_data][unit_amount]"] = s.MontoCentavos.ToString(CultureInfo.InvariantCulture),
            ["line_items[0][price_data][product_data][name]"] = "Pedido BlackHellHeim",
            ["client_reference_id"] = pedido,
            ["metadata[pedido_id]"] = pedido,
            ["expires_at"] = reloj.GetUtcNow().AddHours(o.HorasExpiracion).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            ["success_url"] = UrlRetorno(o.UrlExito, pedido),
            ["cancel_url"] = UrlRetorno(o.UrlCancelacion, pedido)
        };
        for (var i = 0; i < s.Metodos.Count; i++) campos[$"payment_method_types[{i}]"] = s.Metodos[i];
        if (s.Metodos.Contains("oxxo")) campos["payment_method_options[oxxo][expires_after_days]"] = o.DiasVigenciaOxxo.ToString(CultureInfo.InvariantCulture);

        using var peticion = new HttpRequestMessage(HttpMethod.Post, Url) { Content = new FormUrlEncodedContent(campos) };
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ClaveSecreta);
        try
        {
            using var respuesta = await http.SendAsync(peticion, cancelacion);
            if (respuesta.StatusCode == HttpStatusCode.TooManyRequests) throw new ExcepcionCasoDeUso(ErrorUniforme.PasarelaSaturada(contexto.IdCorrelacion));
            if (!respuesta.IsSuccessStatusCode)
            {
                registro.LogWarning("Stripe rechazó la sesión de pago: HTTP {Codigo}.", (int)respuesta.StatusCode); // sin cuerpo ni cabeceras
                throw Fallo();
            }

            using var doc = await JsonDocument.ParseAsync(await respuesta.Content.ReadAsStreamAsync(cancelacion), cancellationToken: cancelacion);
            var raiz = doc.RootElement;
            return new SesionPago(raiz.GetProperty("id").GetString()!, raiz.GetProperty("url").GetString()!,
                DateTimeOffset.FromUnixTimeSeconds(raiz.GetProperty("expires_at").GetInt64()));
        }
        catch (Exception e) when (e is TimeoutException || (e is OperationCanceledException && !cancelacion.IsCancellationRequested))
        {
            throw new ExcepcionCasoDeUso(ErrorUniforme.PasarelaTiempoAgotado(contexto.IdCorrelacion));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw Fallo();
        }
    }

    // El id viene del pedido ya validado; un «pedido» que traiga la URL base se sustituye.
    private static string UrlRetorno(string urlBase, string pedido)
    {
        var url = new UriBuilder(urlBase);
        var previos = url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !Uri.UnescapeDataString(p.Split('=')[0]).Equals("pedido", StringComparison.OrdinalIgnoreCase));
        url.Query = string.Join('&', previos.Append($"pedido={pedido}"));
        return url.Uri.AbsoluteUri;
    }

    private ExcepcionCasoDeUso Fallo() => new(ErrorUniforme.PasarelaFallo(contexto.IdCorrelacion));
}
