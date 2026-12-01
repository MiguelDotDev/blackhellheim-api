using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Infraestructura.Envios;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace BlackHellHeim.Pruebas.Envios;

/// <summary>RF-005: la caché guarda y devuelve las tarifas; la expiración la aplica IMemoryCache (la duración la comprueba EnviosCasosDeUsoPruebas).</summary>
public class CacheCotizacionesEnvioPruebas
{
    [Fact]
    public void DevuelveLasTarifasGuardadas()
    {
        var cache = new CacheCotizacionesEnvio(new MemoryCache(new MemoryCacheOptions()));
        IReadOnlyList<TarifaProveedor> tarifas = [new("STANDARD", "Estándar", 5m, "USD", 1, 2)];

        cache.Set("k", tarifas, TimeSpan.FromMinutes(5));

        Assert.True(cache.TryGet("k", out var guardadas));
        Assert.Equal(tarifas, guardadas);
    }

    [Fact]
    public void UnaClaveDesconocidaNoEstaEnCache() =>
        Assert.False(new CacheCotizacionesEnvio(new MemoryCache(new MemoryCacheOptions())).TryGet("otra", out _));
}
