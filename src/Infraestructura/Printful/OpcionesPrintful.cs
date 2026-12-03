namespace BlackHellHeim.Infraestructura.Printful;

/// <summary>Sección <c>Printful</c> (variables <c>Printful__*</c>). El token nunca se versiona.</summary>
public sealed class OpcionesPrintful
{
    public string Token { get; set; } = "";
    /// <summary>Id de tienda (<c>Printful__IdTienda</c>), no es secreto. El token es de cuenta: los endpoints de tienda (mockup-tasks) exigen <c>X-PF-Store-Id</c>. Vacío = no se envía.</summary>
    public string IdTienda { get; set; } = "";
    public string UrlBase { get; set; } = "https://api.printful.com";
    public int TiempoEsperaSegundos { get; set; } = 10;
    /// <summary>Secreto HMAC del webhook (<c>Printful__SecretoWebhook</c>); vacío = endpoint en 503. Nunca versionado.</summary>
    public string SecretoWebhook { get; set; } = "";
    public string CabeceraFirma { get; set; } = "x-pf-webhook-signature";
    /// <summary>Bandera real (<c>Printful__ConfirmarPedidosReales</c>, HU-30): confirmar genera cobro y envío. Apagada por omisión.</summary>
    public bool ConfirmarPedidosReales { get; set; }
    public int MinutosCache { get; set; } = 10;

    /// <summary>Categorías de playeras en /v2/catalog-categories (verificadas 2026-11-13): 24 hombre, 32 mujer, 38 niños.</summary>
    public int[] CategoriasPlayeras { get; set; } = [24, 32, 38];

    /// <summary>Regiones de venta de Printful que cubren cada país; "worldwide" siempre aplica. A verificar con token real.</summary>
    public Dictionary<string, string[]> RegionesPorPais { get; set; } = new()
    {
        ["MX"] = ["mexico", "north_america", "worldwide"],
        ["US"] = ["usa", "north_america", "worldwide"],
        ["CA"] = ["canada", "north_america", "worldwide"]
    };

    public void Validar()
    {
        if (!Uri.TryCreate(UrlBase, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Printful__UrlBase debe ser una URL https absoluta.");
        }

        if (TiempoEsperaSegundos is < 1 or > 120)
        {
            throw new InvalidOperationException("Printful__TiempoEsperaSegundos debe estar entre 1 y 120.");
        }
    }
}
