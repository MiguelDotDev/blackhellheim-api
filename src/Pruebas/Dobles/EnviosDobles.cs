using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Impresion;

namespace BlackHellHeim.Pruebas.Dobles;

/// <summary>Printful falso solo para cotizar envíos: guarda las solicitudes recibidas y nunca toca la red.</summary>
public sealed class ProveedorEnviosFalso : IProveedorImpresion
{
    public Task<PedidoProveedor?> ObtenerPedidoPorExternalIdAsync(string externalId, CancellationToken cancelacion) => throw new NotImplementedException();
    public Task<PedidoProveedor> CrearPedidoBorradorAsync(SolicitudPedidoProveedor solicitud, CancellationToken cancelacion) => throw new NotImplementedException();
    public Task ConfirmarPedidoAsync(string externalId, CancellationToken cancelacion) => throw new NotImplementedException();

    public List<SolicitudCotizacion> Solicitudes { get; } = [];
    public List<TarifaProveedor> Tarifas { get; } = [new("STANDARD", "Envío estándar", 8.95m, "USD", 3, 7)];
    public Exception? Falla { get; set; }

    public Task<IReadOnlyList<TarifaProveedor>> CotizarEnvioAsync(SolicitudCotizacion solicitud, CancellationToken cancelacion)
    {
        Solicitudes.Add(solicitud);
        return Falla is null ? Task.FromResult<IReadOnlyList<TarifaProveedor>>([.. Tarifas]) : Task.FromException<IReadOnlyList<TarifaProveedor>>(Falla);
    }

    public Task<IReadOnlyList<ProductoPrintfulDto>> ListarProductosAsync(string c, int p, int t, CancellationToken x) => throw new NotSupportedException();
    public Task<ProductoPrintfulDto?> ObtenerProductoAsync(int id, CancellationToken x) => throw new NotSupportedException();
    public Task<IReadOnlyList<VariantePrintfulDto>?> ListarVariantesAsync(int id, string t, string p, CancellationToken x) => throw new NotSupportedException();
    public Task<string> CrearTareaMockupAsync(SolicitudMockup s, CancellationToken c) => throw new NotSupportedException();
    public Task<ResultadoTareaMockup?> ConsultarTareaMockupAsync(string id, CancellationToken c) => throw new NotSupportedException();
    public Task<byte[]?> DescargarImagenAsync(Uri url, long max, CancellationToken c) => throw new NotSupportedException();
}

/// <summary>Caché en memoria que registra la duración pedida (no expira: las pruebas comprueban el valor, no el reloj).</summary>
public sealed class CacheCotizacionesFalsa : ICacheCotizacionesEnvio
{
    public Dictionary<string, (IReadOnlyList<TarifaProveedor> Tarifas, TimeSpan Duracion)> Entradas { get; } = [];

    public bool TryGet(string clave, out IReadOnlyList<TarifaProveedor>? tarifas)
    {
        var hay = Entradas.TryGetValue(clave, out var e);
        tarifas = hay ? e.Tarifas : null;
        return hay;
    }

    public void Set(string clave, IReadOnlyList<TarifaProveedor> tarifas, TimeSpan duracion) => Entradas[clave] = (tarifas, duracion);
}
