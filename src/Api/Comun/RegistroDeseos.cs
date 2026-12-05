using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Deseos;
using BlackHellHeim.Infraestructura.Deseos;

namespace BlackHellHeim.Api.Comun;

public static class RegistroDeseos
{
    public static IServiceCollection AgregarDeseos(this IServiceCollection servicios)
    {
        servicios.AddScoped<IRepositorioDeseos, RepositorioDeseos>();
        servicios.AddScoped<IValidadorSolicitud<ListarDeseosQuery>, ValidadorListarDeseos>();
        return servicios;
    }
}
