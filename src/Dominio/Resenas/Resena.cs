using BlackHellHeim.Dominio.Pedidos;

namespace BlackHellHeim.Dominio.Resenas;

/// <summary>Reseña de una usuaria sobre un diseño; hay a lo más una por pareja.</summary>
public sealed class Resena
{
    public const int MinEstrellas = 1;
    public const int MaxEstrellas = 5;
    public const int MaxComentario = 1000;
    public const int MaxAlias = 40;
    public const string AutoraSinAlias = "Compradora verificada";

    /// <summary>Estados de pedido que acreditan la compra.</summary>
    // shortcut: endurecer a solo Entregado cuando exista HU-32; hoy Enviado es inalcanzable (specs/037, RF-008).
    public static readonly IReadOnlyList<EstadoPedido> EstadosDeCompra =
        [EstadoPedido.Pagado, EstadoPedido.EnProduccion, EstadoPedido.Enviado, EstadoPedido.Entregado];

    public Guid Id { get; private set; }
    public Guid UsuarioId { get; private set; }
    public Guid DisenoId { get; private set; }
    public byte Estrellas { get; private set; }
    public string? Comentario { get; private set; }
    public string? Alias { get; private set; }
    public bool Oculta { get; private set; }
    public DateTimeOffset CreadaUtc { get; private set; }
    public DateTimeOffset ActualizadaUtc { get; private set; }
    /// <summary>Solo en una reseña oculta que su autora borró: sin texto, conserva la marca.</summary>
    public DateTimeOffset? EliminadaUtc { get; private set; }

    public static string? Recortar(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();
}
