using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Registro;
using BlackHellHeim.Aplicacion.Pagos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlackHellHeim.Infraestructura.Pagos;

public sealed partial class PasarelaPagoStripe(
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
            ["locale"] = o.Idioma,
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
        for (var i = 0; i < s.Metodos.Count; i++) campos[$"allowed_payment_method_types[{i}]"] = s.Metodos[i];
        if (s.Metodos.Contains("oxxo")) campos["payment_method_options[oxxo][expires_after_days]"] = o.DiasVigenciaOxxo.ToString(CultureInfo.InvariantCulture);

        using var peticion = new HttpRequestMessage(HttpMethod.Post, Url) { Content = new FormUrlEncodedContent(campos) };
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ClaveSecreta);
        try
        {
            using var respuesta = await http.SendAsync(peticion, cancelacion);
            if (!respuesta.IsSuccessStatusCode) await RegistrarRechazoAsync(respuesta, cancelacion);
            if (respuesta.StatusCode == HttpStatusCode.TooManyRequests) throw new ExcepcionCasoDeUso(ErrorUniforme.PasarelaSaturada(contexto.IdCorrelacion));
            if (!respuesta.IsSuccessStatusCode) throw Fallo();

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

    // Solo los campos de diagnóstico del error; nunca la petición, las cabeceras ni el cuerpo completo.
    private async Task RegistrarRechazoAsync(HttpResponseMessage respuesta, CancellationToken cancelacion)
    {
        string? tipo = null, codigo = null, parametro = null, mensaje = null;
        try
        {
            using var doc = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(cancelacion));
            var error = doc.RootElement.GetProperty("error");
            string? Campo(string nombre) => error.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            (tipo, codigo, parametro, mensaje) = (Campo("type"), Campo("code"), Campo("param"), Campo("message"));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or HttpRequestException)
        {
            // Sin un error legible queda solo el estado HTTP.
        }

        registro.LogWarning("Stripe rechazó la sesión de pago: HTTP {Estado}, tipo {Tipo}, código {Codigo}, parámetro {Parametro}: {Mensaje}",
            (int)respuesta.StatusCode, Seguro(tipo, 60), Seguro(codigo, 80), Seguro(parametro, 120), Seguro(mensaje, 300));
    }

    // Stripe puede repetir una clave (parcialmente oculta) en el mensaje: se quita antes de recortar.
    private static string Seguro(string? texto, int maximo) => TextoRegistro.Limpiar(OcultarClaves(texto ?? "-", Claves()), maximo);

    /// <summary>Si la búsqueda vence, se oculta el texto entero: no rompe el pago ni deja pasar una clave.</summary>
    public static string OcultarClaves(string texto, Regex patron)
    {
        try
        {
            return patron.Replace(texto, "[oculto]");
        }
        catch (RegexMatchTimeoutException)
        {
            return "[oculto]";
        }
    }

    [GeneratedRegex(@"\b(sk|rk|pk|whsec)_[A-Za-z0-9_*]+", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex Claves();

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
