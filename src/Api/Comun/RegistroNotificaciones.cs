using System.Text.Json;
using System.Threading.Channels;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Notificaciones;
using BlackHellHeim.Dominio.Notificaciones;
using BlackHellHeim.Infraestructura.Notificaciones;

namespace BlackHellHeim.Api.Comun;

public static class RegistroNotificaciones
{
    /// <summary>Bandeja y push (HU-35): repositorio, validadores, cola de avisos, su consumidor y el adaptador Web Push.</summary>
    public static IServiceCollection AgregarNotificaciones(this IServiceCollection servicios, IConfiguration configuracion)
    {
        servicios.AddScoped<IRepositorioNotificaciones, RepositorioNotificaciones>();
        servicios.AddScoped<IValidadorSolicitud<ListarNotificacionesQuery>, ValidadorListarNotificaciones>();
        servicios.AddScoped<IValidadorSolicitud<SuscribirPushComando>, ValidadorSuscribirPush>();
        servicios.AddScoped<IValidadorSolicitud<DesuscribirPushComando>, ValidadorDesuscribirPush>();
        // Se leen al resolver: así valen la configuración final del host y la de las pruebas.
        servicios.AddSingleton(sp => sp.GetRequiredService<IConfiguration>().GetSection("Notificaciones").Get<OpcionesNotificaciones>() ?? new());
        servicios.AddSingleton(sp => sp.GetRequiredService<OpcionesNotificaciones>() is var o && o.Disponible
            ? new OpcionesPush(o.Vapid.ClavePublica) : new OpcionesPush((string?)null));
        // La URL de destino es secreta: sin registros del HttpClient; sin redirecciones hacia otros hosts.
        servicios.AddHttpClient<IEnvioNotificaciones, EnvioWebPush>(c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        servicios.AddSingleton<ColaAvisos>();
        servicios.AddSingleton<IAvisoCambioPedido>(sp => sp.GetRequiredService<ColaAvisos>());
        servicios.AddHostedService<ServicioNotificaciones>();
        return servicios;
    }
}

// shortcut: cola en memoria; se pierde si el proceso muere. Si un aviso no puede perderse, pasar a outbox (specs/035).
public sealed class ColaAvisos(ILogger<ColaAvisos> registro) : IAvisoCambioPedido
{
    private readonly Channel<AvisoPedido> _canal = Channel.CreateBounded<AvisoPedido>(1000);

    public ChannelReader<AvisoPedido> Lector => _canal.Reader;

    public void Avisar(AvisoPedido aviso)
    {
        if (!_canal.Writer.TryWrite(aviso)) registro.LogError("Cola de avisos llena o cerrada: pedido {Pedido} en {Estado} sin aviso.", aviso.PedidoId, aviso.Estado);
    }

    public void Cerrar() => _canal.Writer.TryComplete();
}

/// <summary>Escribe cada aviso en la bandeja y, si es nuevo y el push está activo, lo envía. Ningún fallo sale de aquí.</summary>
// shortcut: un consumidor en serie; un push lento (máx. 10 s) retrasa los avisos siguientes. Separar el envío si crece el volumen.
public sealed class ServicioNotificaciones(ColaAvisos cola, IServiceScopeFactory ambitos, OpcionesNotificaciones opciones, ILogger<ServicioNotificaciones> registro)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (opciones.PushActivo && !opciones.Disponible)
            registro.LogWarning("Push apagado: Notificaciones__Vapid__* incompleto o no válido.");
        // Sin el token de parada: al apagar se cierra la cola y se escribe lo pendiente.
        await foreach (var aviso in cola.Lector.ReadAllAsync(CancellationToken.None))
        {
            try
            {
                await ProcesarAsync(aviso);
            }
            catch (Exception e)
            {
                registro.LogError(e, "Pedido {Pedido} en {Estado}: no se pudo notificar.", aviso.PedidoId, aviso.Estado);
            }
        }
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        cola.Cerrar();
        return base.StopAsync(cancellationToken);
    }

    private async Task ProcesarAsync(AvisoPedido aviso)
    {
        if (Notificacion.DePedido(aviso.UsuarioId, aviso.PedidoId, aviso.Estado, aviso.Cuando) is not { } n) return;
        await using var ambito = ambitos.CreateAsyncScope();
        var repo = ambito.ServiceProvider.GetRequiredService<IRepositorioNotificaciones>();
        if (!await repo.CrearAsync(n, CancellationToken.None) || !opciones.Disponible) return;

        var envio = ambito.ServiceProvider.GetRequiredService<IEnvioNotificaciones>();
        var carga = JsonSerializer.Serialize(new { n.Id, n.Tipo, n.Titulo, n.Texto, n.PedidoId }, JsonSerializerOptions.Web);
        var destinos = await repo.ListarDestinosAsync(n.UsuarioId, CancellationToken.None);
        var caducados = await Task.WhenAll(destinos.Select(async d =>
        {
            try
            {
                return await envio.EnviarAsync(d, carga, CancellationToken.None) == ResultadoPush.Caducada ? d.Endpoint : null;
            }
            catch (Exception e)
            {
                // Solo tipo y estado: el mensaje podría traer el endpoint.
                registro.LogWarning("Push fallido del aviso {Aviso}: {Tipo} {Estado}.", n.Id, e.GetType().Name, (e as Lib.Net.Http.WebPush.PushServiceClientException)?.StatusCode);
                return null;
            }
        }));
        foreach (var endpoint in caducados.OfType<string>()) await repo.DesuscribirAsync(n.UsuarioId, endpoint, CancellationToken.None);
    }
}
