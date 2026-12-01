using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Infraestructura.Envios;

namespace BlackHellHeim.Api.Comun;

public static class RegistroEnvios
{
    /// <summary>Cotización de envío: opciones <c>Envio__AvisoAduanal</c> y <c>Envio__MinutosCache</c> validadas al arrancar.</summary>
    public static IServiceCollection AgregarEnvios(this IServiceCollection servicios, IConfiguration configuracion)
    {
        var opciones = configuracion.GetSection("Envio").Get<OpcionesEnvio>() ?? new OpcionesEnvio();
        opciones.Validar();
        servicios.AddSingleton(opciones);
        servicios.AddMemoryCache();
        servicios.AddSingleton<ICacheCotizacionesEnvio, CacheCotizacionesEnvio>();
        servicios.AddScoped<IValidadorSolicitud<CotizarEnvioComando>, ValidadorCotizarEnvio>();
        return servicios;
    }
}
