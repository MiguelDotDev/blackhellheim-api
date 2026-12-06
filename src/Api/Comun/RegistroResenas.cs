using System.Security.Claims;
using System.Threading.RateLimiting;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Resenas;
using BlackHellHeim.Infraestructura.Resenas;

namespace BlackHellHeim.Api.Comun;

public static class RegistroResenas
{
    public const string LimiteEscritura = "guardar-resena";
    public const int IntentosPorMinuto = 10;

    /// <summary>Reseñas (HU-37). El 429 uniforme es el <c>OnRejected</c> del limitador registrado en <see cref="RegistroCreadoras"/>.</summary>
    public static IServiceCollection AgregarResenas(this IServiceCollection servicios)
    {
        servicios.AddScoped<IRepositorioResenas, RepositorioResenas>();
        servicios.AddScoped<IValidadorSolicitud<ListarResenasQuery>, ValidadorListarResenas>();
        servicios.AddScoped<IValidadorSolicitud<ListarResenasAdminQuery>, ValidadorListarResenasAdmin>();
        servicios.AddScoped<IValidadorSolicitud<GuardarResenaComando>, ValidadorGuardarResena>();

        // shortcut: contador por instancia, igual que en HU-31; almacén compartido si se escala a varias réplicas.
        servicios.AddRateLimiter(opciones => opciones.AddPolicy(LimiteEscritura, http => RateLimitPartition.GetFixedWindowLimiter(
            http.User.FindFirstValue("sub") ?? "sin-sesion",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = IntentosPorMinuto, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })));
        return servicios;
    }
}
