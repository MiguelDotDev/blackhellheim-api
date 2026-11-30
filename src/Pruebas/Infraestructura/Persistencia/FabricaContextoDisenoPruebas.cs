using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BlackHellHeim.Pruebas.Infraestructura.Persistencia;

/// <summary>Las migraciones reintentan los fallos transitorios (base serverless pausada).</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class FabricaContextoDisenoPruebas(ContenedorSqlServer sql)
{
    [Fact]
    public async Task LasOpcionesDeMigracionReintentanYMigranUnaBaseVacia()
    {
        var cadena = await sql.CrearBaseAsync();
        await using var contexto = new ContextoBlackHellHeim(FabricaContextoDiseno.Opciones(cadena));

        Assert.True(contexto.Database.CreateExecutionStrategy().RetriesOnFailure);
        await contexto.Database.MigrateAsync();
        Assert.Empty(await contexto.Database.GetPendingMigrationsAsync());
    }
}
