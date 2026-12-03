namespace BlackHellHeim.Dominio.Pedidos;

public enum EstadoBorrador { Creado, Confirmado, Fallido }

/// <summary>Borrador del pedido en el proveedor de impresión (HU-30). <c>Fallido</c> con motivo es la alerta consultable.</summary>
public sealed class BorradorPedido
{
    public const int MaxMotivo = 300;

    private BorradorPedido() { }

    public Guid Id { get; private set; }
    public Guid PedidoId { get; private set; }
    public string? PrintfulOrderId { get; private set; }
    public EstadoBorrador Estado { get; private set; }
    public string? Motivo { get; private set; }
    public DateTimeOffset CreadoUtc { get; private set; }
    public DateTimeOffset ActualizadoUtc { get; private set; }

    public static BorradorPedido Nuevo(Guid pedidoId, DateTimeOffset ahora) =>
        new() { Id = Guid.NewGuid(), PedidoId = pedidoId, Estado = EstadoBorrador.Fallido, CreadoUtc = ahora, ActualizadoUtc = ahora };

    public void RegistrarCreado(string printfulOrderId, DateTimeOffset ahora) => Cambiar(EstadoBorrador.Creado, printfulOrderId, null, ahora);

    public void Confirmar(DateTimeOffset ahora) => Cambiar(EstadoBorrador.Confirmado, PrintfulOrderId, null, ahora);

    public void Fallar(string motivo, DateTimeOffset ahora) =>
        Cambiar(EstadoBorrador.Fallido, PrintfulOrderId, motivo.Length > MaxMotivo ? motivo[..MaxMotivo] : motivo, ahora);

    private void Cambiar(EstadoBorrador estado, string? id, string? motivo, DateTimeOffset ahora)
    {
        (Estado, PrintfulOrderId, Motivo, ActualizadoUtc) = (estado, id, motivo, ahora);
    }
}
