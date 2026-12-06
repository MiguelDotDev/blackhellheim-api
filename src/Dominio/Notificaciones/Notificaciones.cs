using BlackHellHeim.Dominio.Pedidos;

namespace BlackHellHeim.Dominio.Notificaciones;

/// <summary>Aviso de la bandeja (HU-35). Texto plano, sin datos de domicilio ni de pago; hay a lo más uno por pedido y estado.</summary>
public sealed class Notificacion
{
    public const int MaxTipo = 20;
    public const int MaxTitulo = 80;
    public const int MaxTexto = 200;

    private static readonly Dictionary<EstadoPedido, (string Titulo, string Texto)> Mensajes = new()
    {
        [EstadoPedido.Pagado] = ("Pago confirmado", "Recibimos el pago de tu pedido."),
        [EstadoPedido.EnProduccion] = ("Tu pedido está en producción", "Ya estamos preparando tu pedido."),
        [EstadoPedido.Enviado] = ("Tu pedido va en camino", "Tu pedido ya fue enviado."),
        [EstadoPedido.Entregado] = ("Pedido entregado", "Tu pedido quedó marcado como entregado."),
        [EstadoPedido.Cancelado] = ("Pedido cancelado", "Tu pedido fue cancelado."),
        [EstadoPedido.Reembolsado] = ("Pedido reembolsado", "Tu pedido fue reembolsado.")
    };

    /// <summary>Estados de pedido que generan aviso.</summary>
    public static IReadOnlyList<string> Tipos { get; } = [.. Mensajes.Keys.Select(e => e.ToString())];

    public Guid Id { get; private set; }
    public Guid UsuarioId { get; private set; }
    public string Tipo { get; private set; } = "";
    public string Titulo { get; private set; } = "";
    public string Texto { get; private set; } = "";
    public Guid? PedidoId { get; private set; }
    public DateTimeOffset CreadaUtc { get; private set; }
    public DateTimeOffset? LeidaUtc { get; private set; }

    /// <summary>null si el estado no se avisa.</summary>
    public static Notificacion? DePedido(Guid usuarioId, Guid pedidoId, EstadoPedido estado, DateTimeOffset cuando) =>
        Mensajes.TryGetValue(estado, out var m)
            ? new Notificacion { Id = Guid.NewGuid(), UsuarioId = usuarioId, PedidoId = pedidoId, Tipo = estado.ToString(), Titulo = m.Titulo, Texto = m.Texto, CreadaUtc = cuando }
            : null;
}

/// <summary>Dispositivo suscrito a Web Push; el endpoint es único y secreto.</summary>
public sealed class SuscripcionPush
{
    public const int Maximo = 5;
    public const int MaxEndpoint = 1000;
    public const int MaxP256dh = 100;
    public const int MaxAuth = 50;

    // El servidor hace POST a esta URL: solo servicios de push conocidos, para no servir de puente hacia redes internas.
    private static readonly string[] Dominios = [".push.services.mozilla.com", ".push.apple.com", ".notify.windows.com"];

    public Guid Id { get; private set; }
    public Guid UsuarioId { get; private set; }
    public string Endpoint { get; private set; } = "";
    public string EndpointHash { get; private set; } = "";
    public string P256dh { get; private set; } = "";
    public string Auth { get; private set; } = "";
    public DateTimeOffset ActualizadaUtc { get; private set; }

    public static bool EndpointValido(string? endpoint) =>
        endpoint is { Length: <= MaxEndpoint }
        && Uri.TryCreate(endpoint, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0
        && (u.Host == "fcm.googleapis.com" || Dominios.Any(d => u.Host.EndsWith(d, StringComparison.Ordinal)));
}
