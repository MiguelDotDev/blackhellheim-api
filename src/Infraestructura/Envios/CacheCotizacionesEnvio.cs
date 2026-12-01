using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Impresion;
using Microsoft.Extensions.Caching.Memory;

namespace BlackHellHeim.Infraestructura.Envios;

/// <summary>Caché corta en memoria del proceso (RF-005). shortcut: por instancia, sin coordinar entre réplicas; pasar a caché distribuida si se escala a varias.</summary>
public sealed class CacheCotizacionesEnvio(IMemoryCache cache) : ICacheCotizacionesEnvio
{
    public bool TryGet(string clave, out IReadOnlyList<TarifaProveedor>? tarifas) => cache.TryGetValue(clave, out tarifas);

    public void Set(string clave, IReadOnlyList<TarifaProveedor> tarifas, TimeSpan duracion) => cache.Set(clave, tarifas, duracion);
}
