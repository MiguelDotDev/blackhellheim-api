namespace BlackHellHeim.Infraestructura.Pagos;

/// <summary>Sección <c>Stripe</c> (variables <c>Stripe__*</c>). Las claves nunca se versionan.</summary>
public sealed class OpcionesStripe
{
    public string ClaveSecreta { get; set; } = "";
    public string SecretoWebhook { get; set; } = "";
    public string UrlExito { get; set; } = "";
    public string UrlCancelacion { get; set; } = "";
    /// <summary>Una sola variable separada por comas.</summary>
    public string MetodosPago { get; set; } = "card,oxxo";
    public int DiasVigenciaOxxo { get; set; } = 3;
    public int HorasExpiracion { get; set; } = 23;
    /// <summary>Parámetro <c>locale</c> de Checkout: español latinoamericano; <c>auto</c> sigue el navegador.</summary>
    public string Idioma { get; set; } = "es-419";

    // Lista de la referencia de Checkout Sessions (2026-12-04): un valor ajeno haría fallar cada pago con 400.
    private static readonly HashSet<string> Idiomas =
        [.. "auto bg cs da de el en en-GB es es-419 et fi fil fr fr-CA hr hu id it ja ko lt lv ms mt nb nl pl pt pt-BR ro ru sk sl sv th tr vi zh zh-HK zh-TW".Split(' ')];

    /// <summary>Sin clave o sin URLs de retorno el pago responde 503 (no impide arrancar).</summary>
    public bool PagoDisponible => !string.IsNullOrWhiteSpace(ClaveSecreta) && !string.IsNullOrWhiteSpace(UrlExito) && !string.IsNullOrWhiteSpace(UrlCancelacion);

    public IReadOnlyList<string> Metodos() =>
        [.. MetodosPago.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(m => m.ToLowerInvariant()).Distinct()];

    public void Validar()
    {
        var metodos = Metodos();
        if (metodos.Count == 0 || metodos.Any(m => m is not ("card" or "oxxo")))
            throw new InvalidOperationException("Stripe__MetodosPago admite «card» y «oxxo», separados por comas.");
        if (DiasVigenciaOxxo is < 1 or > 7) throw new InvalidOperationException("Stripe__DiasVigenciaOxxo debe estar entre 1 y 7.");
        if (HorasExpiracion is < 1 or > 23) throw new InvalidOperationException("Stripe__HorasExpiracion debe estar entre 1 y 23.");
        if (!Idiomas.Contains(Idioma)) throw new InvalidOperationException("Stripe__Idioma debe ser un valor de locale de Stripe Checkout (por ejemplo es-419 o auto).");
        foreach (var (nombre, valor) in new[] { ("Stripe__UrlExito", UrlExito), ("Stripe__UrlCancelacion", UrlCancelacion) })
            if (!string.IsNullOrWhiteSpace(valor) && !(Uri.TryCreate(valor, UriKind.Absolute, out var u) && u.Scheme is "https" or "http"))
                throw new InvalidOperationException($"{nombre} debe ser una URL absoluta.");
    }
}
