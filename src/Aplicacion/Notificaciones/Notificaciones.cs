using System.Buffers.Text;
using System.ComponentModel.DataAnnotations;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Correlacion;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Dominio.Notificaciones;
using BlackHellHeim.Dominio.Pedidos;
using Mediator;

namespace BlackHellHeim.Aplicacion.Notificaciones;

// --- DTO (contrato 035) ---
public sealed record NotificacionDto(Guid Id, string Tipo, string Titulo, string Texto, Guid? PedidoId, DateTimeOffset CreadaUtc, DateTimeOffset? LeidaUtc);

public sealed record PaginaNotificacionesDto(IReadOnlyList<NotificacionDto> Elementos, int Pagina, int Tamano, int Total, int NoLeidas);

public sealed record ClavePushDto(string ClavePublica);

/// <summary>Los campos admiten nulo para responder 400 uniforme cuando faltan; el contrato los declara obligatorios.</summary>
public sealed class SuscripcionPushSolicitud
{
    [Required]
    public string? Endpoint { get; init; }

    [Required]
    public string? P256dh { get; init; }

    [Required]
    public string? Auth { get; init; }
}

public sealed class BajaPushSolicitud
{
    [Required]
    public string? Endpoint { get; init; }
}

// --- Puertos ---
public sealed record AvisoPedido(Guid UsuarioId, Guid PedidoId, EstadoPedido Estado, DateTimeOffset Cuando);

/// <summary>Gancho del cambio de estado: solo encola; no espera ni escribe.</summary>
public interface IAvisoCambioPedido
{
    void Avisar(AvisoPedido aviso);
}

public sealed record DestinoPush(string Endpoint, string P256dh, string Auth);

public enum ResultadoPush { Enviado, Caducada }

/// <summary>Puerto de Web Push (constitución VII). Un fallo distinto de la caducidad sale como excepción.</summary>
public interface IEnvioNotificaciones
{
    Task<ResultadoPush> EnviarAsync(DestinoPush destino, string carga, CancellationToken cancelacion);
}

/// <param name="ClavePublica">null si el push está apagado o mal configurado.</param>
public sealed record OpcionesPush(string? ClavePublica);

public interface IRepositorioNotificaciones
{
    /// <summary>false si ese pedido ya tenía aviso de ese tipo.</summary>
    Task<bool> CrearAsync(Notificacion notificacion, CancellationToken cancelacion);

    Task<(IReadOnlyList<NotificacionDto> Elementos, int Total, int NoLeidas)> ListarAsync(Guid usuarioId, bool soloNoLeidas, int salto, int tamano, CancellationToken cancelacion);

    /// <summary>false si la usuaria no tiene ese aviso.</summary>
    Task<bool> LeerAsync(Guid usuarioId, Guid id, CancellationToken cancelacion);

    Task LeerTodasAsync(Guid usuarioId, CancellationToken cancelacion);

    /// <summary>Alta o actualización por endpoint; deja a la usuaria con a lo más <see cref="SuscripcionPush.Maximo"/>.</summary>
    Task SuscribirAsync(Guid usuarioId, DestinoPush destino, CancellationToken cancelacion);

    Task DesuscribirAsync(Guid usuarioId, string endpoint, CancellationToken cancelacion);

    Task<IReadOnlyList<DestinoPush>> ListarDestinosAsync(Guid usuarioId, CancellationToken cancelacion);
}

// --- Casos de uso ---
public sealed record ListarNotificacionesQuery(Guid UsuarioId, int? Pagina, int? Tamano, bool SoloNoLeidas) : IQuery<ResultadoCasoDeUso<PaginaNotificacionesDto>>;

public sealed record LeerNotificacionComando(Guid UsuarioId, Guid Id) : ICommand<ResultadoCasoDeUso<bool>>;

public sealed record LeerTodasComando(Guid UsuarioId) : ICommand<ResultadoCasoDeUso<bool>>;

public sealed record ObtenerClavePushQuery : IQuery<ResultadoCasoDeUso<ClavePushDto>>;

public sealed record SuscribirPushComando(Guid UsuarioId, SuscripcionPushSolicitud Datos) : ICommand<ResultadoCasoDeUso<bool>>;

public sealed record DesuscribirPushComando(Guid UsuarioId, BajaPushSolicitud Datos) : ICommand<ResultadoCasoDeUso<bool>>;

public sealed class ValidadorListarNotificaciones : IValidadorSolicitud<ListarNotificacionesQuery>
{
    public const int TamanoPorOmision = 20;

    public IReadOnlyList<ErrorCampo> Validar(ListarNotificacionesQuery q)
    {
        var e = new List<ErrorCampo>();
        if (q.Pagina is < 1) e.Add(new ErrorCampo("pagina", "La página debe ser 1 o mayor."));
        if (q.Tamano is < 1 or > 50) e.Add(new ErrorCampo("tamano", "El tamaño debe estar entre 1 y 50."));
        return e;
    }
}

public sealed class ValidadorSuscribirPush : IValidadorSolicitud<SuscribirPushComando>
{
    public IReadOnlyList<ErrorCampo> Validar(SuscribirPushComando c)
    {
        var e = new List<ErrorCampo>();
        if (!SuscripcionPush.EndpointValido(c.Datos.Endpoint))
            e.Add(new ErrorCampo("endpoint", "El endpoint debe ser una URL https de un servicio de push admitido."));
        if (Bytes(c.Datos.P256dh, SuscripcionPush.MaxP256dh) is not { Length: 65 } clave || clave[0] != 4)
            e.Add(new ErrorCampo("p256dh", "La clave p256dh no es válida."));
        if (Bytes(c.Datos.Auth, SuscripcionPush.MaxAuth) is not { Length: 16 })
            e.Add(new ErrorCampo("auth", "La clave auth no es válida."));
        return e;
    }

    private static byte[]? Bytes(string? texto, int maximo) =>
        texto is not null && texto.Length <= maximo && Base64Url.IsValid(texto) ? Base64Url.DecodeFromChars(texto) : null;
}

public sealed class ValidadorDesuscribirPush : IValidadorSolicitud<DesuscribirPushComando>
{
    public IReadOnlyList<ErrorCampo> Validar(DesuscribirPushComando c) =>
        c.Datos.Endpoint is { Length: > 0 and <= SuscripcionPush.MaxEndpoint } ? [] : [new ErrorCampo("endpoint", "El endpoint es obligatorio.")];
}

public sealed class ManejadorListarNotificaciones(IRepositorioNotificaciones repo)
    : IQueryHandler<ListarNotificacionesQuery, ResultadoCasoDeUso<PaginaNotificacionesDto>>
{
    public async ValueTask<ResultadoCasoDeUso<PaginaNotificacionesDto>> Handle(ListarNotificacionesQuery q, CancellationToken cancelacion)
    {
        var (pagina, tamano) = (q.Pagina ?? 1, q.Tamano ?? ValidadorListarNotificaciones.TamanoPorOmision);
        var salto = (int)Math.Min((long)(pagina - 1) * tamano, int.MaxValue);
        var (elementos, total, noLeidas) = await repo.ListarAsync(q.UsuarioId, q.SoloNoLeidas, salto, tamano, cancelacion);
        return ResultadoCasoDeUso<PaginaNotificacionesDto>.Exito(new(elementos, pagina, tamano, total, noLeidas));
    }
}

public sealed class ManejadorLeerNotificacion(IRepositorioNotificaciones repo, IContextoEjecucion contexto)
    : ICommandHandler<LeerNotificacionComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(LeerNotificacionComando c, CancellationToken cancelacion) =>
        await repo.LeerAsync(c.UsuarioId, c.Id, cancelacion)
            ? ResultadoCasoDeUso<bool>.Exito(true)
            : ResultadoCasoDeUso<bool>.Fallo(ErrorUniforme.NoEncontrado("No existe esa notificación.", contexto.IdCorrelacion));
}

public sealed class ManejadorLeerTodas(IRepositorioNotificaciones repo) : ICommandHandler<LeerTodasComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(LeerTodasComando c, CancellationToken cancelacion)
    {
        await repo.LeerTodasAsync(c.UsuarioId, cancelacion);
        return ResultadoCasoDeUso<bool>.Exito(true);
    }
}

public sealed class ManejadorObtenerClavePush(OpcionesPush opciones, IContextoEjecucion contexto)
    : IQueryHandler<ObtenerClavePushQuery, ResultadoCasoDeUso<ClavePushDto>>
{
    public ValueTask<ResultadoCasoDeUso<ClavePushDto>> Handle(ObtenerClavePushQuery q, CancellationToken cancelacion) =>
        ValueTask.FromResult(opciones.ClavePublica is { } clave
            ? ResultadoCasoDeUso<ClavePushDto>.Exito(new(clave))
            : ResultadoCasoDeUso<ClavePushDto>.Fallo(ErrorUniforme.NoEncontrado("El push no está configurado.", contexto.IdCorrelacion)));
}

public sealed class ManejadorSuscribirPush(IRepositorioNotificaciones repo) : ICommandHandler<SuscribirPushComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(SuscribirPushComando c, CancellationToken cancelacion)
    {
        await repo.SuscribirAsync(c.UsuarioId, new(c.Datos.Endpoint!, c.Datos.P256dh!, c.Datos.Auth!), cancelacion);
        return ResultadoCasoDeUso<bool>.Exito(true);
    }
}

public sealed class ManejadorDesuscribirPush(IRepositorioNotificaciones repo) : ICommandHandler<DesuscribirPushComando, ResultadoCasoDeUso<bool>>
{
    public async ValueTask<ResultadoCasoDeUso<bool>> Handle(DesuscribirPushComando c, CancellationToken cancelacion)
    {
        await repo.DesuscribirAsync(c.UsuarioId, c.Datos.Endpoint!, cancelacion);
        return ResultadoCasoDeUso<bool>.Exito(true);
    }
}
