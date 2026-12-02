using BlackHellHeim.Aplicacion.Pagos;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Webhooks;
using BlackHellHeim.Infraestructura.Pagos;
using Microsoft.Extensions.Options;

namespace BlackHellHeim.Api.Comun;

public static class RegistroPagos
{
    /// <summary>Pago con Stripe (HU-29): opciones <c>Stripe__*</c> validadas al arrancar, pasarela, intentos y consumidor del webhook.</summary>
    public static IServiceCollection AgregarPagos(this IServiceCollection servicios, IConfiguration configuracion)
    {
        (configuracion.GetSection("Stripe").Get<OpcionesStripe>() ?? new OpcionesStripe()).Validar();
        servicios.Configure<OpcionesStripe>(configuracion.GetSection("Stripe"));
        servicios.AddScoped(sp =>
        {
            var o = sp.GetRequiredService<IOptions<OpcionesStripe>>().Value;
            return new OpcionesPago(o.PagoDisponible, o.Metodos());
        });
        // Sin reintentos: repetir la creación dejaría sesiones de más; reintenta la clienta.
        servicios.AddHttpClient<IPasarelaPago, PasarelaPagoStripe>(c => c.Timeout = TimeSpan.FromSeconds(15));
        servicios.AddScoped<IRepositorioPagos, RepositorioPagos>();
        servicios.AddScoped<ManejadorRecalcularPedidoPendiente>();
        servicios.AddScoped<ManejadorMarcarPedidoPagado>();
        servicios.AddScoped<IManejadorEventoProveedor, ManejadorPagoStripe>();
        return servicios;
    }
}
