namespace BlackHellHeim.Dominio.Deseos;

/// <summary>Diseño guardado en la lista de deseos de una usuaria; la identidad es la pareja.</summary>
public sealed class Deseo
{
    /// <summary>Máximo de diseños visibles por usuaria.</summary>
    public const int Maximo = 100;

    private Deseo() { }

    public Guid UsuarioId { get; private set; }
    public Guid DisenoId { get; private set; }
    public DateTimeOffset CreadoUtc { get; private set; }
}
