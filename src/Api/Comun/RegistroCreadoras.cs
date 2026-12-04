using System.Security.Claims;
using System.Threading.RateLimiting;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Creadoras;
using BlackHellHeim.Infraestructura.Creadoras;

namespace BlackHellHeim.Api.Comun;

public static class RegistroCreadoras
{
    public const string LimiteValidacion = "validar-codigo-creadora";
    public const int IntentosPorMinuto = 10;

    /// <summary>Códigos de creadora (HU-31): repositorio, validadores y límite de intentos de validación por usuaria.</summary>
    public static IServiceCollection AgregarCreadoras(this IServiceCollection servicios)
    {
        servicios.AddScoped<IRepositorioCodigosCreadora, RepositorioCodigosCreadora>();
        servicios.AddScoped<IValidadorSolicitud<ValidarCodigoCreadoraQuery>, ValidadorValidarCodigoCreadora>();
        servicios.AddScoped<IValidadorSolicitud<CrearCodigoCreadoraComando>, ValidadorCrearCodigoCreadora>();
        servicios.AddScoped<IValidadorSolicitud<ListarCodigosCreadoraQuery>, ValidadorListarCodigosCreadora>();

        servicios.AddRateLimiter(opciones =>
        {
            // shortcut: el contador vive en cada instancia; con varias réplicas el límite se multiplica. Pasar a un almacén compartido si se escala.
            opciones.AddPolicy(LimiteValidacion, http => RateLimitPartition.GetFixedWindowLimiter(
                http.User.FindFirstValue("sub") ?? "sin-sesion",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = IntentosPorMinuto, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            opciones.OnRejected = async (contexto, _) =>
            {
                var http = contexto.HttpContext;
                var correlacion = http.RequestServices.GetRequiredService<IContextoEjecucion>().IdCorrelacion;
                await TraductorProblemas.Traducir(ErrorUniforme.DemasiadasSolicitudes(60, correlacion), http.Request.Path.Value ?? "/").ExecuteAsync(http);
            };
        });
        return servicios;
    }
}
