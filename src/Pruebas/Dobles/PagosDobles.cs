using BlackHellHeim.Aplicacion.Pagos;
using BlackHellHeim.Dominio.Pagos;
using BlackHellHeim.Dominio.Pedidos;

namespace BlackHellHeim.Pruebas.Dobles;

public sealed class RepositorioPagosEnMemoria : IRepositorioPagos
{
    public List<IntentoPago> Intentos { get; } = [];

    /// <summary>Intento que «otra petición» guarda justo antes que el nuestro.</summary>
    public IntentoPago? Rival { get; set; }

    public Task<IReadOnlyList<IntentoPago>> ListarAsync(Guid pedidoId, CancellationToken cancelacion) =>
        Task.FromResult<IReadOnlyList<IntentoPago>>([.. Intentos.Where(i => i.PedidoId == pedidoId)]);

    public Task<IntentoPago?> ObtenerPorSesionAsync(string sesionId, CancellationToken cancelacion) =>
        Task.FromResult(Intentos.FirstOrDefault(i => i.SesionStripeId == sesionId));

    public Task<bool> GuardarInicioAsync(Pedido pedido, IntentoPago nuevo, CancellationToken cancelacion)
    {
        if (Rival is not null)
        {
            Intentos.Add(Rival);
            Rival = null;
            return Task.FromResult(false);
        }

        Intentos.Add(nuevo);
        return Task.FromResult(true);
    }

    public Task<bool> GuardarAsync(IntentoPago intento, CancellationToken cancelacion) => Task.FromResult(true);
}

public sealed class PasarelaPagoFalsa(TimeProvider reloj) : IPasarelaPago
{
    private int _n;

    public List<SolicitudSesionPago> Solicitudes { get; } = [];
    public Exception? Fallo { get; set; }

    public Task<SesionPago> CrearSesionAsync(SolicitudSesionPago solicitud, CancellationToken cancelacion)
    {
        if (Fallo is not null) throw Fallo;
        lock (Solicitudes) Solicitudes.Add(solicitud);
        var n = Interlocked.Increment(ref _n);
        return Task.FromResult(new SesionPago($"cs_test_{n}", $"https://checkout.stripe.test/{n}", reloj.GetUtcNow().AddHours(23)));
    }
}
