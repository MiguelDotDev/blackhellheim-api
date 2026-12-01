using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Infraestructura.Carritos;

namespace BlackHellHeim.Api.Comun;

public static class RegistroCarritos
{
    /// <summary>Carrito del servidor: opciones <c>Carrito__MaxLineas</c> y <c>Carrito__MaxCantidad</c> validadas al arrancar.</summary>
    public static IServiceCollection AgregarCarritos(this IServiceCollection servicios, IConfiguration configuracion)
    {
        var opciones = configuracion.GetSection("Carrito").Get<OpcionesCarrito>() ?? new OpcionesCarrito();
        opciones.Validar();
        servicios.AddSingleton(opciones);
        servicios.AddScoped<IRepositorioCarritos, RepositorioCarritos>();
        servicios.AddScoped<IValidadorSolicitud<FijarLineaCarritoComando>, ValidadorFijarLineaCarrito>();
        servicios.AddScoped<IValidadorSolicitud<FusionarCarritoComando>, ValidadorFusionarCarrito>();
        return servicios;
    }
}
