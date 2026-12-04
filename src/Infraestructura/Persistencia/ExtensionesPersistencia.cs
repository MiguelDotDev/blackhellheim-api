using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlackHellHeim.Infraestructura.Persistencia;

public static class ExtensionesPersistencia
{
    // Peticiones: esperas de ~0, 1, 3, 7, 15 y 15 s (~41 s más los intentos) para que la base serverless despierte (40613).
    public const int MaximoReintentos = 6;
    public static readonly TimeSpan EsperaMaxima = TimeSpan.FromSeconds(15);

    /// <summary>Registra el contexto con SQL Server y ámbito. No conecta al registrarse.</summary>
    public static IServiceCollection AgregarPersistencia(this IServiceCollection servicios, string cadenaConexion)
    {
        servicios.AddDbContext<ContextoBlackHellHeim>(
            opciones => opciones.UseSqlServer(cadenaConexion, sql => sql.EnableRetryOnFailure(MaximoReintentos, EsperaMaxima, null)),
            ServiceLifetime.Scoped);
        return servicios;
    }
}
