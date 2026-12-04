using System.Data.Common;
using System.Reflection;
using System.Runtime.CompilerServices;
using BlackHellHeim.Dominio.Mockups;
using BlackHellHeim.Infraestructura.Mockups;
using BlackHellHeim.Infraestructura.Persistencia;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Infraestructura.Persistencia;

/// <summary>El contexto de la API reintenta los fallos transitorios (40613: base serverless pausada).</summary>
[Collection(ColeccionSqlServer.Nombre)]
public class ReintentosPruebas(ContenedorSqlServer sql)
{
    private static ServiceProvider Servicios(string cadena, params IInterceptor[] interceptores)
    {
        var servicios = new ServiceCollection().AgregarPersistencia(cadena);
        if (interceptores.Length > 0) servicios.ConfigureDbContext<ContextoBlackHellHeim>(o => o.AddInterceptors(interceptores));
        return servicios.BuildServiceProvider();
    }

    private async Task<string> BaseMigradaAsync()
    {
        var cadena = await sql.CrearBaseAsync();
        await using var c = new ContextoBlackHellHeim(FabricaContextoDiseno.Opciones(cadena));
        await c.Database.MigrateAsync();
        return cadena;
    }

    [Fact]
    public async Task UnFalloTransitorioSeReintentaYLaConsultaResponde()
    {
        var fallo = new FalloDeComando(40613, "[Tiendas]", veces: 2);
        await using var servicios = Servicios(await BaseMigradaAsync(), fallo);
        await using var ambito = servicios.CreateAsyncScope();

        var total = await ambito.ServiceProvider.GetRequiredService<ContextoBlackHellHeim>().Tiendas.CountAsync();

        Assert.Equal(2, total);
        Assert.Equal(3, fallo.Intentos);
    }

    [Fact]
    public async Task UnErrorNoTransitorioNoSeReintenta()
    {
        var fallo = new FalloDeComando(208, "[Tiendas]", veces: 1);
        await using var servicios = Servicios(await BaseMigradaAsync(), fallo);
        await using var ambito = servicios.CreateAsyncScope();

        await Assert.ThrowsAsync<SqlException>(() => ambito.ServiceProvider.GetRequiredService<ContextoBlackHellHeim>().Tiendas.CountAsync());
        Assert.Equal(1, fallo.Intentos);
    }

    [Theory]
    [InlineData(false)] // falla dentro de la transacción
    [InlineData(true)] // la transacción se confirma pero se pierde la respuesta
    public async Task CompletarUnMockupSobreviveAUnFalloTransitorio(bool despuesDeConfirmar)
    {
        var cadena = await BaseMigradaAsync();
        var e = new EscenarioMockups();
        var tarea = TareaMockup.Crear(e.Diseno.Id, "task-1", e.Reloj.Ahora);
        await using (var c = new ContextoBlackHellHeim(FabricaContextoDiseno.Opciones(cadena)))
        {
            c.Disenos.Add(e.Diseno);
            c.TareasMockup.Add(tarea);
            await c.SaveChangesAsync();
        }

        IInterceptor fallo = despuesDeConfirmar ? new FalloTrasConfirmar() : new FalloDeComando(40613, "[ImagenesMockup]", veces: 1);
        await using var servicios = Servicios(cadena, fallo);
        await using var ambito = servicios.CreateAsyncScope();
        var repositorio = new RepositorioMockups(ambito.ServiceProvider.GetRequiredService<ContextoBlackHellHeim>());

        var completada = await repositorio.CompletarAsync(
            tarea.Id, [ImagenMockup.Crear(tarea.Id, "White", "front", "https://x.test/a.png", "mockups/a.png")], e.Reloj.Ahora, default);

        Assert.True(completada);
        Assert.Equal(1, await sql.ConsultarEscalarAsync<int>(cadena, "SELECT COUNT(*) FROM ImagenesMockup"));
        Assert.Equal("Completada", await sql.ConsultarEscalarAsync<string>(cadena, "SELECT Estado FROM TareasMockup"));
    }

    // SqlException no tiene constructor público; se arma por reflexión solo en pruebas.
    private static SqlException Error(int numero)
    {
        const BindingFlags privado = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        var error = (SqlError)RuntimeHelpers.GetUninitializedObject(typeof(SqlError));
        typeof(SqlError).GetField("_number", privado)!.SetValue(error, numero);
        var errores = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        typeof(SqlErrorCollection).GetMethod("Add", privado)!.Invoke(errores, [error]);
        var crear = typeof(SqlException).GetMethods(privado)
            .Single(m => m.Name == "CreateException" && m.GetParameters().Select(p => p.ParameterType).SequenceEqual([typeof(SqlErrorCollection), typeof(string)]));
        return (SqlException)crear.Invoke(null, [errores, "16.0"])!;
    }

    private sealed class FalloDeComando(int numero, string fragmento, int veces) : DbCommandInterceptor
    {
        public int Intentos { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(fragmento) && ++Intentos <= veces) throw Error(numero);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class FalloTrasConfirmar : DbTransactionInterceptor
    {
        private bool _fallado;

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (_fallado) return Task.CompletedTask;
            _fallado = true;
            throw Error(40613);
        }
    }
}
