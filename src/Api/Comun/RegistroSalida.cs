using System.Text.Json;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Mockups;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Pedidos;
using BlackHellHeim.Infraestructura.Printful;
using Microsoft.Extensions.Options;

namespace BlackHellHeim.Api.Comun;

public static class RegistroSalida
{
    /// <summary>Outbox y borrador en Printful (HU-30): opciones <c>Salida__*</c> validadas al arrancar y despachador.</summary>
    public static IServiceCollection AgregarSalida(this IServiceCollection servicios, IConfiguration configuracion)
    {
        var opciones = configuracion.GetSection("Salida").Get<OpcionesSalida>() ?? new OpcionesSalida();
        opciones.Validar();
        servicios.AddSingleton(opciones);
        servicios.AddScoped(sp =>
        {
            var mockups = sp.GetRequiredService<OpcionesMockups>(); // misma posición y técnica que los mockups
            return new OpcionesBorrador(sp.GetRequiredService<IOptions<OpcionesPrintful>>().Value.ConfirmarPedidosReales, mockups.Posicion, mockups.Tecnica);
        });
        servicios.AddScoped<IRepositorioBorradores, RepositorioBorradores>();
        servicios.AddScoped<IRepositorioSalida, RepositorioSalida>();
        servicios.AddScoped<CrearBorradorPrintful>();
        servicios.AddHostedService<ServicioDespachoSalida>();
        return servicios;
    }
}

/// <summary>Sección <c>Salida</c>: despacho del outbox.</summary>
public sealed class OpcionesSalida
{
    public bool Activa { get; set; } = true;
    public int IntervaloSegundos { get; set; } = 15;

    public void Validar()
    {
        if (IntervaloSegundos is < 1 or > 3600) throw new InvalidOperationException("Salida__IntervaloSegundos debe estar entre 1 y 3600.");
    }
}

/// <summary>
/// Consume <c>pedido.pagado</c> del outbox y crea el borrador (HU-30). Cada mensaje se reclama con una actualización
/// condicional y queda apartado: si el proceso cae, otra instancia lo retoma al vencer el apartado. Un reintento
/// no duplica el borrador porque antes se busca por <c>external_id</c>.
/// </summary>
public sealed class ServicioDespachoSalida(IServiceScopeFactory ambitos, OpcionesSalida opciones, TimeProvider reloj, ILogger<ServicioDespachoSalida> registro)
    : BackgroundService
{
    public const int MaximoIntentos = 5;
    public static readonly TimeSpan Apartado = TimeSpan.FromMinutes(10);
    // Menor que el apartado: un envío lento se corta antes de que otra instancia pueda retomarlo.
    private static readonly TimeSpan LimitePorMensaje = TimeSpan.FromMinutes(5);
    private const int MaximoPorCiclo = 20;

    protected override async Task ExecuteAsync(CancellationToken parada)
    {
        if (!opciones.Activa)
        {
            registro.LogInformation("Despacho del outbox desactivado (Salida__Activa=false).");
            return;
        }

        using var temporizador = new PeriodicTimer(TimeSpan.FromSeconds(opciones.IntervaloSegundos), reloj);
        try
        {
            while (await temporizador.WaitForNextTickAsync(parada))
            {
                try
                {
                    await CicloAsync(parada);
                }
                catch (Exception e) when (!parada.IsCancellationRequested)
                {
                    registro.LogWarning(e, "Ciclo del outbox fallido; se reintenta en el siguiente.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // apagado normal
        }
    }

    /// <summary>Un ciclo; separado del temporizador para probarlo con reloj falso.</summary>
    public async Task CicloAsync(CancellationToken cancelacion)
    {
        await using var ambito = ambitos.CreateAsyncScope();
        // Sin token todo fallaría: no se gastan intentos y los mensajes esperan.
        if (string.IsNullOrWhiteSpace(ambito.ServiceProvider.GetRequiredService<IOptions<OpcionesPrintful>>().Value.Token)) return;
        var salida = ambito.ServiceProvider.GetRequiredService<IRepositorioSalida>();
        foreach (var mensaje in await salida.ListarVencidosAsync(MensajeSalida.PedidoPagado, reloj.GetUtcNow(), MaximoPorCiclo, cancelacion))
        {
            try
            {
                await DespacharAsync(mensaje, cancelacion);
            }
            catch (Exception e) when (!cancelacion.IsCancellationRequested)
            {
                // No se pudo ni anotar: el apartado vence y se retoma; los demás mensajes siguen.
                registro.LogError(e, "Mensaje {Mensaje} sin anotar; se retoma al vencer el apartado.", mensaje.Id);
            }
        }
    }

    private async Task DespacharAsync(MensajePendiente mensaje, CancellationToken cancelacion)
    {
        await using var ambito = ambitos.CreateAsyncScope();
        var salida = ambito.ServiceProvider.GetRequiredService<IRepositorioSalida>();
        var ahora = reloj.GetUtcNow();
        if (!await salida.ReclamarAsync(mensaje.Id, mensaje.Intentos, ahora, ahora + Apartado, cancelacion)) return;
        var intento = mensaje.Intentos + 1;

        if (LeerPedidoId(mensaje.Carga) is not { } pedidoId)
        {
            registro.LogError("Mensaje {Mensaje} con carga ilegible.", mensaje.Id);
            await salida.AnotarAsync(mensaje.Id, intento, reloj.GetUtcNow(), null, "Carga ilegible.", cancelacion);
            return;
        }

        string motivo;
        if (intento > MaximoIntentos)
        {
            motivo = "Intentos agotados: el proceso se interrumpió sin anotar el resultado.";
        }
        else
        {
            try
            {
                using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelacion);
                limite.CancelAfter(LimitePorMensaje);
                await using var trabajo = ambitos.CreateAsyncScope();
                var r = await trabajo.ServiceProvider.GetRequiredService<CrearBorradorPrintful>().EjecutarAsync(pedidoId, limite.Token);
                if (r.Resultado == ResultadoBorrador.Fallido)
                    registro.LogError("Pedido {Pedido} pagado sin borrador: {Motivo}. Revisar BorradoresPedido.", pedidoId, r.Motivo);
                else
                    registro.LogInformation("Pedido {Pedido}: borrador {Resultado}.", pedidoId, r.Resultado);
                await salida.AnotarAsync(mensaje.Id, intento, reloj.GetUtcNow(), null, r.Resultado == ResultadoBorrador.Fallido ? r.Motivo : null, cancelacion);
                return;
            }
            catch (Exception e) when (!cancelacion.IsCancellationRequested)
            {
                // Solo el código o el tipo: el detalle de la excepción queda en el registro.
                motivo = "Falla temporal: " + (e is ExcepcionCasoDeUso c ? c.Error.Codigo : e.GetType().Name);
                registro.LogWarning(e, "Pedido {Pedido}, intento {Intento}: {Motivo}", pedidoId, intento, motivo);
                if (intento < MaximoIntentos)
                {
                    var proximo = reloj.GetUtcNow() + TimeSpan.FromSeconds(30 * Math.Pow(2, intento));
                    await salida.AnotarAsync(mensaje.Id, intento, null, proximo, motivo, cancelacion);
                    return;
                }
            }
        }

        // Ámbito nuevo: el contexto del intento fallido puede haber quedado con cambios a medias.
        await using var cierre = ambitos.CreateAsyncScope();
        await cierre.ServiceProvider.GetRequiredService<CrearBorradorPrintful>().RegistrarFalloAsync(pedidoId, motivo, cancelacion);
        registro.LogError("Pedido {Pedido} pagado sin borrador tras agotar los intentos: {Motivo}. Revisar BorradoresPedido.", pedidoId, motivo);
        await salida.AnotarAsync(mensaje.Id, intento, reloj.GetUtcNow(), null, motivo, cancelacion);
    }

    private static Guid? LeerPedidoId(string carga)
    {
        try
        {
            using var json = JsonDocument.Parse(carga);
            return json.RootElement.TryGetProperty("pedidoId", out var v) && v.TryGetGuid(out var id) ? id : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
