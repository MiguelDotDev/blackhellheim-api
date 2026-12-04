using System.Text.Json;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Pagos;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Webhooks;
using BlackHellHeim.Dominio.Pagos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Pagos;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BlackHellHeim.Pruebas.Pagos;

/// <summary>T008, T015 y T016: iniciar el pago, marcar pagado y consumir los eventos, con dobles.</summary>
public class PagosCasosDeUsoPruebas
{
    private static readonly Guid Usuaria = Guid.NewGuid();

    private readonly RepositorioCarritosEnMemoria _catalogo = new();
    private readonly RepositorioPedidosEnMemoria _pedidos = new();
    private readonly RepositorioPagosEnMemoria _pagos = new();
    private readonly ProveedorEnviosFalso _proveedor = new();
    private readonly CalculadoraPreciosFalsa _precios = new();
    private readonly CacheCotizacionesFalsa _cache = new();
    private readonly ContextoEjecucionFalso _contexto = new() { IdCorrelacion = "corr" };
    private readonly RelojFalso _reloj = new(new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
    private readonly PasarelaPagoFalsa _pasarela;
    private readonly Avisos _avisos = new();

    public PagosCasosDeUsoPruebas() => _pasarela = new PasarelaPagoFalsa(_reloj);

    private sealed class Avisos : ILogger<ManejadorPagoStripe>
    {
        public List<string> Textos { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) Textos.Add(formatter(state, exception));
        }
    }

    private ManejadorCotizarEnvio Cotizador() => new(_catalogo, _proveedor, _precios, _cache, new OpcionesEnvio(), _contexto);
    private ManejadorRecalcularPedidoPendiente Recalculo() => new(_pedidos, _catalogo, _precios, Cotizador(), _reloj, _contexto);
    private ManejadorMarcarPedidoPagado Marcar() => new(_pedidos, _pagos, _catalogo, _reloj, _contexto);
    private ManejadorPagoStripe Consumidor() => new(_pagos, Marcar(), _reloj, _avisos);

    private ManejadorIniciarPago Iniciar(bool disponible = true, params string[] metodos) =>
        new(_pedidos, _pagos, _pasarela, Recalculo(), new OpcionesPago(disponible, metodos.Length > 0 ? metodos : ["card", "oxxo"]), _reloj, _contexto);

    /// <summary>Pedido pendiente de 579 MXN (2 × 200 + 179 de envío).</summary>
    private async Task<Pedido> Pedido()
    {
        var d = _catalogo.AgregarDiseno("calavera");
        var v = _catalogo.AgregarVariante();
        _catalogo.Relacionar(d, v);
        await new ManejadorCrearPedido(_pedidos, _catalogo, _precios, Cotizador(), new RepositorioCodigosEnMemoria(), new BlackHellHeim.Aplicacion.Carritos.OpcionesCarrito(), _reloj, _contexto)
            .Handle(new(Usuaria, "k1", new CrearPedidoSolicitud
            {
                Domicilio = new("Ana", "5512345678", "Calle 1", "CDMX", "CDMX", "06600"),
                Lineas = [new("calavera", v.Id, 2)], MetodoEnvioId = "STANDARD"
            }), default);
        return _pedidos.Pedidos[0];
    }

    private async Task<(Pedido P, IntentoPago I)> ConSesion()
    {
        var p = await Pedido();
        Assert.True((await Iniciar().Handle(new(Usuaria, p.Id), default)).EsExito);
        return (p, _pagos.Intentos.Single());
    }

    private Task Evento(string tipo, string sesion = "cs_test_1", string estado = "paid", long monto = 57900, string moneda = "mxn", string pi = "pi_1", string referencia = "ref")
    {
        var cuerpo = JsonSerializer.Serialize(new
        {
            id = "evt", type = tipo,
            data = new { @object = new { id = sesion, payment_status = estado, amount_total = monto, currency = moneda, payment_intent = pi, client_reference_id = referencia } }
        });
        return Consumidor().ManejarAsync(new EventoRecibido(Guid.NewGuid(), "stripe", "evt", tipo, cuerpo), default);
    }

    private int Pagados => _pedidos.Mensajes.Count(m => m.Tipo == "pedido.pagado");

    private async Task<TipoError> Error(ManejadorIniciarPago m, Guid usuaria, Guid pedido)
    {
        var r = await m.Handle(new(usuaria, pedido), default);
        Assert.False(r.EsExito);
        return r.Error!.Tipo;
    }

    // --- Iniciar ---
    [Fact]
    public async Task IniciarRecalculaCreaLaSesionPorElTotalEnCentavosYGuardaElIntento()
    {
        var p = await Pedido();
        _precios.TipoCambio = 25m;
        _cache.Entradas.Clear();

        var r = await Iniciar().Handle(new(Usuaria, p.Id), default);

        Assert.Equal("https://checkout.stripe.test/1", r.Valor!.Url);
        Assert.Equal(624m, p.TotalMxn);
        var s = Assert.Single(_pasarela.Solicitudes);
        Assert.Equal((p.Id, 62400L), (s.PedidoId, s.MontoCentavos));
        Assert.Equal(["card", "oxxo"], s.Metodos);
        var i = Assert.Single(_pagos.Intentos);
        Assert.Equal((EstadoIntento.Creado, 62400L, "cs_test_1"), (i.Estado, i.MontoCentavos, i.SesionStripeId));
    }

    [Fact]
    public async Task LaSesionVigenteSeReutilizaSinRecalcularNiLlamarAStripe()
    {
        var (p, _) = await ConSesion();
        _precios.TipoCambio = 25m;
        _cache.Entradas.Clear();

        var r = await Iniciar().Handle(new(Usuaria, p.Id), default);

        Assert.Equal("https://checkout.stripe.test/1", r.Valor!.Url);
        Assert.Equal(579m, p.TotalMxn);
        Assert.Single(_pasarela.Solicitudes);
    }

    [Theory]
    [InlineData("vencida")]
    [InlineData("checkout.session.expired")]
    [InlineData("checkout.session.async_payment_failed")]
    public async Task UnaSesionVencidaExpiradaOFallidaSeSustituyePorOtraRecalculada(string caso)
    {
        var (p, anterior) = await ConSesion();
        if (caso == "vencida") _reloj.Ahora = _reloj.Ahora.AddHours(24);
        else await Evento(caso);
        _precios.TipoCambio = 25m;
        _cache.Entradas.Clear();

        var r = await Iniciar().Handle(new(Usuaria, p.Id), default);

        Assert.Equal("https://checkout.stripe.test/2", r.Valor!.Url);
        Assert.Equal(624m, p.TotalMxn);
        Assert.Equal(caso.EndsWith("failed") ? EstadoIntento.Fallido : EstadoIntento.Expirado, anterior.Estado);
        Assert.Equal(2, _pagos.Intentos.Count);
    }

    [Fact]
    public async Task ConUnaFichaPendienteOUnCobroEnRevisionEsConflictoSinSesionNiRecalculo()
    {
        var (p, i) = await ConSesion();
        await Evento("checkout.session.completed", estado: "unpaid");
        _precios.TipoCambio = 25m;
        _cache.Entradas.Clear();
        Assert.Equal(TipoError.Conflicto, await Error(Iniciar(), Usuaria, p.Id));

        i.RegistrarCobro(1, "mxn", "pi", AlertaPago.ImporteDistinto, _reloj.Ahora);
        Assert.Equal(TipoError.Conflicto, await Error(Iniciar(), Usuaria, p.Id));
        Assert.Single(_pasarela.Solicitudes);
        Assert.Equal(579m, p.TotalMxn);
    }

    [Fact]
    public async Task PedidoAjenoInexistenteNoPendienteOSinConfiguracion()
    {
        var p = await Pedido();
        Assert.Equal(TipoError.NoEncontrado, await Error(Iniciar(), Guid.NewGuid(), p.Id));
        Assert.Equal(TipoError.NoEncontrado, await Error(Iniciar(), Usuaria, Guid.NewGuid()));
        Assert.Equal(TipoError.NoDisponible, await Error(Iniciar(disponible: false), Usuaria, p.Id));
        p.Cancelar(_reloj.Ahora);
        Assert.Equal(TipoError.Conflicto, await Error(Iniciar(), Usuaria, p.Id));
        Assert.Empty(_pasarela.Solicitudes);
    }

    [Fact]
    public async Task UnMetodoDeEnvioQueDesaparecioEs400YStripeCaidoNoTocaElPedido()
    {
        var p = await Pedido();
        _precios.TipoCambio = 25m;
        _cache.Entradas.Clear();
        _pasarela.Fallo = new ExcepcionCasoDeUso(ErrorUniforme.PasarelaFallo("c"));
        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(async () => await Iniciar().Handle(new(Usuaria, p.Id), default));
        Assert.Equal(579m, p.TotalMxn);
        Assert.Empty(_pagos.Intentos);

        _pasarela.Fallo = null;
        _proveedor.Tarifas.Clear();
        _cache.Entradas.Clear();
        Assert.Equal(TipoError.Validacion, await Error(Iniciar(), Usuaria, p.Id));
        Assert.Empty(_pasarela.Solicitudes);
    }

    [Fact]
    public async Task FueraDeLosLimitesDeOxxoSoloSeOfreceTarjetaYSinMetodosEs400()
    {
        var p = await Pedido();
        _precios.TipoCambio = 2000m; // envío 17 900 MXN: total por encima de 10 000
        _cache.Entradas.Clear();
        Assert.Equal(TipoError.Validacion, await Error(Iniciar(true, "oxxo"), Usuaria, p.Id));

        await Iniciar().Handle(new(Usuaria, p.Id), default);

        Assert.Equal(["card"], Assert.Single(_pasarela.Solicitudes).Metodos);
    }

    [Fact]
    public async Task SiOtraPeticionGanaSeDevuelveSuSesion()
    {
        var p = await Pedido();
        _pagos.Rival = IntentoPago.Crear(p.Id, "cs_rival", "https://checkout.stripe.test/rival", 57900, _reloj.Ahora.AddHours(23), _reloj.Ahora);

        var r = await Iniciar().Handle(new(Usuaria, p.Id), default);

        Assert.Equal("https://checkout.stripe.test/rival", r.Valor!.Url);
        Assert.Single(_pagos.Intentos);
    }

    // --- Marcar pagado ---
    [Theory]
    [InlineData(57900L, "mxn", ResultadoPago.Marcado)]
    [InlineData(57899L, "mxn", ResultadoPago.ImporteDistinto)]
    [InlineData(57900L, "usd", ResultadoPago.ImporteDistinto)]
    [InlineData(null, "mxn", ResultadoPago.ImporteDistinto)]
    public async Task SoloSeMarcaSiMonedaEImporteCoinciden(long? monto, string moneda, ResultadoPago esperado)
    {
        var (p, i) = await ConSesion();

        var r = await Marcar().Handle(new(p.Id, monto, new CobroSesion(i.SesionStripeId, moneda, "pi_1")), default);

        Assert.Equal(esperado, r.Valor!.Resultado);
        var marcado = esperado == ResultadoPago.Marcado;
        Assert.Equal(marcado ? EstadoPedido.Pagado : EstadoPedido.PendientePago, p.Estado);
        Assert.Equal(marcado ? 1 : 0, Pagados);
        Assert.Equal(EstadoIntento.Pagado, i.Estado);
        Assert.Equal(marcado ? null : AlertaPago.ImporteDistinto, i.Alerta);
    }

    [Theory]
    [InlineData(EstadoPedido.Pagado, ResultadoPago.YaEstabaPagado)]
    [InlineData(EstadoPedido.EnProduccion, ResultadoPago.YaEstabaPagado)]
    [InlineData(EstadoPedido.Enviado, ResultadoPago.YaEstabaPagado)]
    [InlineData(EstadoPedido.Entregado, ResultadoPago.YaEstabaPagado)]
    [InlineData(EstadoPedido.Cancelado, ResultadoPago.NoPagable)]
    [InlineData(EstadoPedido.Reembolsado, ResultadoPago.NoPagable)]
    public async Task UnPedidoQueYaNoEstaPendienteNoSeVuelveAMarcar(EstadoPedido estado, ResultadoPago esperado)
    {
        var p = await Pedido();
        var t = _reloj.Ahora;
        if (estado == EstadoPedido.Cancelado) p.Cancelar(t);
        else p.MarcarPagado(t);
        if (estado is EstadoPedido.EnProduccion or EstadoPedido.Enviado or EstadoPedido.Entregado) p.IniciarProduccion(t);
        if (estado is EstadoPedido.Enviado or EstadoPedido.Entregado) p.Enviar(t);
        if (estado == EstadoPedido.Entregado) p.Entregar(t);
        if (estado == EstadoPedido.Reembolsado) p.Reembolsar(t);

        var r = await Marcar().Handle(new(p.Id, 57900), default);

        Assert.Equal(esperado, r.Valor!.Resultado);
        Assert.Equal(estado, p.Estado);
        Assert.Equal(0, Pagados);
    }

    // --- Consumidor ---
    [Fact]
    public void ConsumeLosCuatroEventosDeStripe()
    {
        Assert.Equal("stripe", Consumidor().Proveedor);
        Assert.Equal(["checkout.session.async_payment_failed", "checkout.session.async_payment_succeeded", "checkout.session.completed", "checkout.session.expired"],
            Consumidor().Tipos.Order());
    }

    [Fact]
    public async Task CompletedPagadoMarcaElPedido()
    {
        var (p, i) = await ConSesion();
        await Evento("checkout.session.completed");
        Assert.Equal((EstadoPedido.Pagado, EstadoIntento.Pagado, "pi_1"), (p.Estado, i.Estado, i.PaymentIntentId));
        Assert.Equal(1, Pagados);
    }

    [Fact]
    public async Task OxxoQuedaPendienteYElExitoAsincronoPagaAunSiElIntentoYaExpiro()
    {
        var (p, i) = await ConSesion();
        await Evento("checkout.session.completed", estado: "unpaid");
        Assert.Equal((EstadoPedido.PendientePago, EstadoIntento.Pendiente), (p.Estado, i.Estado));
        await Evento("checkout.session.expired");
        Assert.Equal(EstadoIntento.Expirado, i.Estado);
        await Evento("checkout.session.completed", estado: "unpaid"); // desordenado: aviso, sin cambios
        Assert.Equal(EstadoIntento.Expirado, i.Estado);
        Assert.NotEmpty(_avisos.Textos);

        await Evento("checkout.session.async_payment_succeeded");

        Assert.Equal((EstadoPedido.Pagado, EstadoIntento.Pagado), (p.Estado, i.Estado));
    }

    [Fact]
    public async Task ElFalloAsincronoDejaElIntentoFallidoYElPedidoPendiente()
    {
        var (p, i) = await ConSesion();
        await Evento("checkout.session.async_payment_failed");
        Assert.Equal((EstadoPedido.PendientePago, EstadoIntento.Fallido), (p.Estado, i.Estado));
    }

    [Theory]
    [InlineData(100L, "mxn")]
    [InlineData(57900L, "usd")]
    public async Task UnCobroDistintoQuedaComoAlertaSinMarcarPagado(long monto, string moneda)
    {
        var (p, i) = await ConSesion();
        await Evento("checkout.session.completed", monto: monto, moneda: moneda);
        Assert.Equal(EstadoPedido.PendientePago, p.Estado);
        Assert.Equal((AlertaPago.ImporteDistinto, monto, moneda), (i.Alerta!.Value, i.MontoCobradoCentavos!.Value, i.MonedaCobrada));
        Assert.NotEmpty(_avisos.Textos);
        Assert.Equal(0, Pagados);
    }

    [Fact]
    public async Task UnaSesionDesconocidaSeAceptaConAvisoYReferencia()
    {
        await ConSesion();
        await Evento("checkout.session.completed", sesion: "cs_otra", referencia: "pedido-xyz");
        Assert.Contains(_avisos.Textos, t => t.Contains("pedido-xyz"));
        Assert.Equal(0, Pagados);
    }

    [Fact]
    public async Task UnaSegundaSesionPagadaQuedaComoDuplicadoAunqueElPedidoYaEsteEnProduccion()
    {
        var (p, primero) = await ConSesion();
        _reloj.Ahora = _reloj.Ahora.AddHours(24);
        await Iniciar().Handle(new(Usuaria, p.Id), default);
        await Evento("checkout.session.completed", sesion: "cs_test_2", pi: "pi_2");
        p.IniciarProduccion(_reloj.Ahora);

        await Evento("checkout.session.completed"); // la primera sesión también se cobró
        await Evento("checkout.session.async_payment_succeeded", sesion: "cs_test_2"); // la ya registrada: nada

        Assert.Equal((AlertaPago.PagoDuplicado, "pi_1", 57900L), (primero.Alerta!.Value, primero.PaymentIntentId, primero.MontoCobradoCentavos!.Value));
        Assert.Null(_pagos.Intentos[1].Alerta);
        Assert.Equal(EstadoPedido.EnProduccion, p.Estado);
        Assert.Equal(1, Pagados);
    }

    [Fact]
    public async Task UnPedidoCanceladoCobradoQuedaConAlerta()
    {
        var (p, i) = await ConSesion();
        p.Cancelar(_reloj.Ahora);
        await Evento("checkout.session.completed");
        Assert.Equal(AlertaPago.PedidoNoPagable, i.Alerta);
    }
}
