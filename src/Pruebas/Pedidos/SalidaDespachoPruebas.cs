using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Disenos;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Printful;
using BlackHellHeim.Pruebas.Dobles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>HU-30 (T008): despachador del outbox con reloj falso.</summary>
public class SalidaDespachoPruebas
{
    private readonly RelojFalso _reloj = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly RepositorioPedidosEnMemoria _pedidos = new();
    private readonly RepositorioBorradoresEnMemoria _borradores = new();
    private readonly RepositorioSalidaEnMemoria _salida = new();
    private readonly DisenosSoloLectura _disenos = new();
    private readonly RepositorioCarritosEnMemoria _catalogo = new();
    private readonly ProveedorPedidosFalso _printful = new();
    private readonly OpcionesPrintful _opcionesPrintful = new() { Token = "no-real" };
    private readonly Variante _variante = Variante.Crear(ProductoBase.Crear(71, "Playera", "T-SHIRT"), 7001, "Black", "#111111", "M", 10m);

    private (Pedido Pedido, RepositorioSalidaEnMemoria.Mensaje Mensaje) Encolar(bool conArte = true)
    {
        var ahora = _reloj.Ahora;
        _catalogo.Variantes[_variante.Id] = new(_variante.Id, "Black", "M", 10m, true);
        var d = Diseno.Crear("d" + Guid.NewGuid().ToString("N"), null, ahora);
        if (conArte) d.AsignarArte(ArchivoArte.Crear("https://a.test/a.png", "a.png", "image/png", 10, 4500, 5400, new string('a', 64), ahora), ahora);
        d.ReemplazarVariantes([_variante], ahora);
        _disenos.Disenos.Add(d);
        var p = Pedido.Crear(Guid.NewGuid(), "k", new string('0', 64), [new(d.Id, _variante.Id, 1, 399m)], new("STANDARD", "E", 3, 7, 99m),
            new("Ana", "55", "Calle", "CDMX", "CDMX", "06600"), ahora);
        p.MarcarPagado(ahora);
        _pedidos.Pedidos.Add(p);
        return (p, _salida.Agregar($$"""{"pedidoId":"{{p.Id}}","usuarioId":"{{p.UsuarioId}}"}"""));
    }

    private ServicioDespachoSalida Despachador()
    {
        var s = new ServiceCollection();
        s.AddSingleton<IRepositorioPedidos>(_pedidos).AddSingleton<IRepositorioBorradores>(_borradores).AddSingleton<IRepositorioSalida>(_salida)
            .AddSingleton<IRepositorioDisenos>(_disenos).AddSingleton<IRepositorioCarritos>(_catalogo).AddSingleton<IProveedorImpresion>(_printful)
            .AddSingleton<TimeProvider>(_reloj).AddSingleton(new OpcionesBorrador(false, "front", "dtg"))
            .AddSingleton(Options.Create(_opcionesPrintful)).AddScoped<CrearBorradorPrintful>();
        return new ServicioDespachoSalida(s.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), new OpcionesSalida(), _reloj,
            NullLogger<ServicioDespachoSalida>.Instance);
    }

    [Fact]
    public async Task UnMensajeConBorradorCreadoQuedaProcesadoSinError()
    {
        var (_, m) = Encolar();

        await Despachador().CicloAsync(default);
        await Despachador().CicloAsync(default);

        Assert.Equal((_reloj.Ahora, (string?)null, 1), (m.Procesado!.Value, m.Error, m.Intentos));
        Assert.Single(_printful.Creaciones);
    }

    [Fact]
    public async Task LaFallaTemporalReintentaConEsperaCrecienteYAlQuintoIntentoQuedaLaAlerta()
    {
        var (_, m) = Encolar();
        _printful.FalloAlCrear = new ExcepcionCasoDeUso(ErrorUniforme.ProveedorFallo("c"));
        var d = Despachador();

        foreach (var segundos in new[] { 60, 120, 240, 480 })
        {
            await d.CicloAsync(default);
            Assert.Null(m.Procesado);
            Assert.NotNull(m.Error);
            Assert.Equal(_reloj.Ahora.AddSeconds(segundos), m.Proximo);
            Assert.Empty(_borradores.Borradores); // un fallo no se registra como borrador creado
            await d.CicloAsync(default);          // antes de tiempo no se toca
            _reloj.Ahora = m.Proximo!.Value;
        }

        await d.CicloAsync(default);

        Assert.Equal(5, m.Intentos);
        Assert.NotNull(m.Procesado);
        Assert.NotNull(m.Error);
        Assert.Equal(EstadoBorrador.Fallido, _borradores.Borradores.Single().Estado);
    }

    [Fact]
    public async Task UnMensajeQueFallaNoBloqueaALosDemas()
    {
        var (_, malo) = Encolar(conArte: false);
        var ilegible = _salida.Agregar("no es json");
        var (_, bueno) = Encolar();

        await Despachador().CicloAsync(default);

        Assert.NotNull(malo.Error);
        Assert.NotNull(malo.Procesado);
        Assert.NotNull(ilegible.Error);
        Assert.NotNull(ilegible.Procesado);
        Assert.Null(bueno.Error);
        Assert.NotNull(bueno.Procesado);
    }

    [Fact]
    public async Task UnMensajeReclamadoPorUnProcesoCaidoSeRetomaAlVencerElApartado()
    {
        var (_, m) = Encolar();
        await _salida.ReclamarAsync(m.Id, 0, _reloj.Ahora, _reloj.Ahora + ServicioDespachoSalida.Apartado, default); // y el proceso muere

        await Despachador().CicloAsync(default);
        Assert.Null(m.Procesado);

        _reloj.Ahora += ServicioDespachoSalida.Apartado;
        await Despachador().CicloAsync(default);
        Assert.NotNull(m.Procesado);
        Assert.Null(m.Error);
    }

    [Fact]
    public async Task UnProcesoQueSiempreCaeAgotaLosIntentosYQuedaMarcado()
    {
        var (_, m) = Encolar();
        m.Intentos = ServicioDespachoSalida.MaximoIntentos;

        await Despachador().CicloAsync(default);

        Assert.NotNull(m.Procesado);
        Assert.NotNull(m.Error);
        Assert.Empty(_printful.Creaciones);
        Assert.Equal(EstadoBorrador.Fallido, _borradores.Borradores.Single().Estado);
    }

    [Fact]
    public async Task SinTokenDePrintfulNoSeGastanIntentos()
    {
        var (_, m) = Encolar();
        _opcionesPrintful.Token = "";

        await Despachador().CicloAsync(default);

        Assert.Equal((0, (DateTimeOffset?)null), (m.Intentos, m.Procesado));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3601)]
    public void ElIntervaloFueraDeRangoNoArranca(int segundos) =>
        Assert.Throws<InvalidOperationException>(() => new OpcionesSalida { IntervaloSegundos = segundos }.Validar());

    [Fact]
    public void LaBanderaRealYElDespachoTienenValoresPorOmisionSeguros()
    {
        Assert.False(new OpcionesPrintful().ConfirmarPedidosReales);
        Assert.Equal((true, 15), (new OpcionesSalida().Activa, new OpcionesSalida().IntervaloSegundos));
    }
}
