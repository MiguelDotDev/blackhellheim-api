namespace BlackHellHeim.Dominio.Pagos;

public enum EstadoIntento { Creado, Pendiente, Pagado, Fallido, Expirado }

/// <summary>Motivo por el que un cobro de Stripe no se aplicó al pedido y requiere revisión manual.</summary>
public enum AlertaPago { ImporteDistinto, PagoDuplicado, PedidoNoPagable }

/// <summary>Intento de pago de un pedido: una sesión de Stripe Checkout. <c>Pagado</c> significa que Stripe cobró.</summary>
public sealed class IntentoPago
{
    private IntentoPago() { }

    public Guid Id { get; private set; }
    public Guid PedidoId { get; private set; }
    public string SesionStripeId { get; private set; } = "";
    public string Url { get; private set; } = "";
    public EstadoIntento Estado { get; private set; }
    public string? Metodo { get; private set; }
    public long MontoCentavos { get; private set; }
    public AlertaPago? Alerta { get; private set; }
    public long? MontoCobradoCentavos { get; private set; }
    public string? MonedaCobrada { get; private set; }
    public string? PaymentIntentId { get; private set; }
    public DateTimeOffset CreadoUtc { get; private set; }
    public DateTimeOffset ExpiraUtc { get; private set; }
    public DateTimeOffset ActualizadoUtc { get; private set; }

    public static IntentoPago Crear(Guid pedidoId, string sesionId, string url, long montoCentavos, DateTimeOffset expira, DateTimeOffset ahora) => new()
    {
        Id = Guid.NewGuid(), PedidoId = pedidoId, SesionStripeId = sesionId, Url = url, Estado = EstadoIntento.Creado,
        MontoCentavos = montoCentavos, ExpiraUtc = expira, CreadoUtc = ahora, ActualizadoUtc = ahora
    };

    /// <summary>Sesión que todavía se puede devolver a la clienta.</summary>
    public bool Reutilizable(DateTimeOffset ahora) => Estado == EstadoIntento.Creado && ExpiraUtc > ahora;

    /// <summary>Ficha emitida (pago diferido); false si el intento ya no admite el cambio.</summary>
    public bool MarcarPendiente(string metodo, DateTimeOffset ahora)
    {
        if (!Cambiar(EstadoIntento.Pendiente, ahora, EstadoIntento.Creado)) return false;
        Metodo = metodo;
        return true;
    }

    public bool MarcarFallido(DateTimeOffset ahora) => Cambiar(EstadoIntento.Fallido, ahora, EstadoIntento.Creado, EstadoIntento.Pendiente);

    public bool Expirar(DateTimeOffset ahora) => Cambiar(EstadoIntento.Expirado, ahora, EstadoIntento.Creado, EstadoIntento.Pendiente);

    /// <summary>La evidencia de cobro manda: vale desde cualquier estado salvo <c>Pagado</c> (false: ya estaba registrado).</summary>
    public bool RegistrarCobro(long? montoCentavos, string? moneda, string? paymentIntent, AlertaPago? alerta, DateTimeOffset ahora)
    {
        if (!Cambiar(EstadoIntento.Pagado, ahora, EstadoIntento.Creado, EstadoIntento.Pendiente, EstadoIntento.Fallido, EstadoIntento.Expirado)) return false;
        MontoCobradoCentavos = montoCentavos;
        MonedaCobrada = moneda is { Length: > 3 } ? moneda[..3] : moneda;
        PaymentIntentId = paymentIntent is { Length: > 100 } ? paymentIntent[..100] : paymentIntent;
        Alerta = alerta;
        return true;
    }

    private bool Cambiar(EstadoIntento destino, DateTimeOffset ahora, params EstadoIntento[] desde)
    {
        if (!desde.Contains(Estado)) return false;
        Estado = destino;
        ActualizadoUtc = ahora;
        return true;
    }
}
