using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BlackHellHeim.Infraestructura.Persistencia;

/// <summary>
/// Fábrica de tiempo de diseño para <c>dotnet ef</c> y el bundle de migraciones. Lee <c>ConnectionStrings__BlackHellHeim</c>;
/// si falta, falla nombrando la variable y sin imprimir ningún valor.
/// </summary>
public sealed class FabricaContextoDiseno : IDesignTimeDbContextFactory<ContextoBlackHellHeim>
{
    public const string NombreVariable = "ConnectionStrings__BlackHellHeim";

    public ContextoBlackHellHeim CreateDbContext(string[] args)
    {
        var cadena = Environment.GetEnvironmentVariable(NombreVariable);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            throw new InvalidOperationException(
                $"Falta la variable de entorno {NombreVariable}. Copia .env.example a .env, define la contraseña y cárgalo.");
        }

        return new ContextoBlackHellHeim(Opciones(cadena));
    }

    // Base serverless pausada (error 40613): hasta 8 reintentos con espera creciente, ~2 min en total.
    public static DbContextOptions<ContextoBlackHellHeim> Opciones(string cadena) =>
        new DbContextOptionsBuilder<ContextoBlackHellHeim>()
            .UseSqlServer(cadena, sql => sql.EnableRetryOnFailure(8, TimeSpan.FromSeconds(30), null))
            .Options;
}
