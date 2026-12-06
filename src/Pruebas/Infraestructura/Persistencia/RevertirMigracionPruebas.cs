using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Infraestructura.Persistencia;

/// <summary>HU-43: aplicar y revertir AgregarResenas sin perder datos, con los mismos SQL que la demostración.</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class RevertirMigracionPruebas(ContenedorSqlServer sql)
{
    private const string Previa = "AgregarListaDeseos";
    private const string Demostrada = "AgregarResenas";

    [Fact]
    public async Task AplicarYRevertirResenasNoPierdeDatos()
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = new ContextoBlackHellHeim(new DbContextOptionsBuilder<ContextoBlackHellHeim>().UseSqlServer(cadena).Options);
        var migrador = c.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrador.MigrateAsync(Previa);
        await EjecutarAsync(cadena, "sembrar");
        var historialPrevio = (await c.Database.GetAppliedMigrationsAsync()).ToList();
        var antes = await VolcarAsync(cadena);
        Assert.NotEmpty(antes["dbo.Pedidos"]);

        await migrador.MigrateAsync(Demostrada);
        Assert.EndsWith(Demostrada, (await c.Database.GetAppliedMigrationsAsync()).Last());
        SinCambios(antes, await VolcarAsync(cadena));
        await EjecutarAsync(cadena, "resenas");
        var resenas = (await VolcarAsync(cadena))["dbo.Resenas"];
        Assert.Equal(2, resenas.Count);
        await EjecutarAsync(cadena, "respaldar");

        await migrador.MigrateAsync(Previa);
        Assert.Equal(historialPrevio, await c.Database.GetAppliedMigrationsAsync());
        var revertida = await VolcarAsync(cadena);
        Assert.DoesNotContain("dbo.Resenas", revertida.Keys);
        Assert.Equal(resenas, revertida["respaldo.Resenas"]);
        SinCambios(antes, revertida);

        await migrador.MigrateAsync(Demostrada);
        await EjecutarAsync(cadena, "restaurar");
        var restaurada = await VolcarAsync(cadena);
        Assert.Equal(resenas, restaurada["dbo.Resenas"]);
        Assert.DoesNotContain("respaldo.Resenas", restaurada.Keys);
        SinCambios(antes, restaurada);
    }

    private static void SinCambios(Dictionary<string, List<string>> antes, Dictionary<string, List<string>> despues)
    {
        foreach (var (tabla, filas) in antes) Assert.Equal(filas, despues[tabla]);
    }

    private static async Task EjecutarAsync(string cadena, string nombre)
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(raiz!.FullName, "BlackHellHeim.sln"))) raiz = raiz.Parent;
        var texto = await File.ReadAllTextAsync(Path.Combine(raiz.FullName, "scripts", "migracion", nombre + ".sql"));
        await using var conexion = new SqlConnection(cadena);
        await conexion.OpenAsync();
        await using var comando = new SqlCommand(texto, conexion);
        await comando.ExecuteNonQueryAsync();
    }

    /// <summary>Contenido completo de cada tabla (salvo el historial), con las filas ordenadas.</summary>
    private static async Task<Dictionary<string, List<string>>> VolcarAsync(string cadena)
    {
        await using var conexion = new SqlConnection(cadena);
        await conexion.OpenAsync();
        var tablas = await LeerAsync(conexion, "SELECT SCHEMA_NAME(schema_id) + '.' + name FROM sys.tables WHERE name <> '__EFMigrationsHistory'");
        var volcado = new Dictionary<string, List<string>>();
        foreach (var tabla in tablas) volcado[tabla] = await LeerAsync(conexion, $"SELECT * FROM {tabla}");
        return volcado;
    }

    private static async Task<List<string>> LeerAsync(SqlConnection conexion, string consulta)
    {
        await using var comando = new SqlCommand(consulta, conexion);
        await using var lector = await comando.ExecuteReaderAsync();
        var filas = new List<string>();
        while (await lector.ReadAsync())
        {
            var valores = new object[lector.FieldCount];
            lector.GetValues(valores);
            filas.Add(string.Join('|', valores.Select(v => v is byte[] b ? Convert.ToHexString(b) : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture))));
        }

        filas.Sort(StringComparer.Ordinal);
        return filas;
    }
}
