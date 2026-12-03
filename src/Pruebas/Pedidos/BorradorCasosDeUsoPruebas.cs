using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Pruebas.Dobles;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>HU-30 (T006, T009, T011): borrador con Printful y repositorios dobles; nunca red.</summary>
public class BorradorCasosDeUsoPruebas
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly RepositorioPedidosEnMemoria _pedidos = new();
    private readonly RepositorioBorradoresEnMemoria _borradores = new();
    private readonly DisenosSoloLectura _disenos = new();
    private readonly RepositorioCarritosEnMemoria _catalogo = new();
    private readonly ProveedorPedidosFalso _printful = new();
    private readonly Variante _variante;

    public BorradorCasosDeUsoPruebas()
    {
        _variante = Variante.Crear(ProductoBase.Crear(71, "Playera", "T-SHIRT"), 7001, "Black", "#111111", "M", 10m);
        _catalogo.Variantes[_variante.Id] = new(_variante.Id, "Black", "M", 10m, true);
        _catalogo.IdsProveedor[_variante.Id] = 7001;
    }

    private Diseno NuevoDiseno(string nombre, bool conArte = true)
    {
        var d = BlackHellHeim.Dominio.Disenos.Diseno.Crear(nombre, null, Ahora);
        if (conArte)
            d.AsignarArte(ArchivoArte.Crear($"https://a.test/{nombre}.png", $"{nombre}.png", "image/png", 10, 4500, 5400, new string('a', 64), Ahora), Ahora);
        d.ReemplazarVariantes([_variante], Ahora);
        _disenos.Disenos.Add(d);
        return d;
    }

    private Pedido Pagado(params Diseno[] disenos)
    {
        if (disenos.Length == 0) disenos = [NuevoDiseno("calavera")];
        var p = Pedido.Crear(Guid.NewGuid(), "k", new string('0', 64),
            [.. disenos.Select(d => new LineaNuevaPedido(d.Id, _variante.Id, 2, 399m))],
            new EnvioPedido("STANDARD", "Estándar", 3, 7, 99m),
            new DomicilioPedido("Ana", "5512345678", "Calle 1", "Guadalajara", "Jalisco", "44100"), Ahora);
        p.MarcarPagado(Ahora);
        _pedidos.Pedidos.Add(p);
        return p;
    }

    private CrearBorradorPrintful Caso(bool confirmar = false) =>
        new(_pedidos, _borradores, _disenos, _catalogo, _printful, new OpcionesBorrador(confirmar, "front", "dtg"), new RelojFalso(Ahora));

    private Task<ResultadoCrearBorrador> Ejecutar(Pedido p, bool confirmar = false) => Caso(confirmar).EjecutarAsync(p.Id, default);

    [Fact]
    public async Task ConLaBanderaApagadaQuedaElBorradorCreadoYElPedidoSiguePagado()
    {
        var p = Pagado();

        Assert.Equal(ResultadoBorrador.Creado, (await Ejecutar(p)).Resultado);

        var s = Assert.Single(_printful.Creaciones);
        Assert.Equal(p.Id.ToString("N"), s.ExternalId);
        Assert.Equal("STANDARD", s.MetodoEnvio);
        Assert.Equal(new DestinatarioProveedor("Ana", "5512345678", "Calle 1", "Guadalajara", "Jalisco", "44100", "MX"), s.Destinatario);
        Assert.Equal(new LineaPedidoProveedor(7001, 2, "https://a.test/calavera.png", "front", "dtg"), Assert.Single(s.Lineas));
        var b = Assert.Single(_borradores.Borradores);
        Assert.Equal((EstadoBorrador.Creado, "101", (string?)null), (b.Estado, b.PrintfulOrderId, b.Motivo));
        Assert.Empty(_printful.Confirmaciones);
        Assert.Equal(EstadoPedido.Pagado, p.Estado);
    }

    [Fact]
    public async Task CadaLineaLlevaElArteDeSuDisenoAunqueCompartanVariante()
    {
        await Ejecutar(Pagado(NuevoDiseno("calavera"), NuevoDiseno("lobo")));

        Assert.Equal(["https://a.test/calavera.png", "https://a.test/lobo.png"], _printful.Creaciones.Single().Lineas.Select(l => l.ArteUrl).Order());
    }

    [Fact]
    public async Task UnPedidoCanceladoOReembolsadoSeDescartaSinLlamarAPrintful()
    {
        var p = Pagado();
        p.Reembolsar(Ahora);

        Assert.Equal(ResultadoBorrador.Descartado, (await Ejecutar(p)).Resultado);
        Assert.Empty(_printful.Creaciones);
        Assert.Empty(_borradores.Borradores);
    }

    private async Task FallaDefinitiva(Pedido p, string parteDelMotivo)
    {
        var r = await Ejecutar(p);

        Assert.Equal(ResultadoBorrador.Fallido, r.Resultado);
        Assert.Contains(parteDelMotivo, r.Motivo);
        var b = Assert.Single(_borradores.Borradores);
        Assert.Equal((EstadoBorrador.Fallido, r.Motivo), (b.Estado, b.Motivo));
        Assert.Equal(EstadoPedido.Pagado, p.Estado);
    }

    [Fact]
    public Task UnDisenoSinArteEsFallaDefinitiva() => FallaDefinitiva(Pagado(NuevoDiseno("sin", conArte: false)), "arte");

    [Fact]
    public Task UnaVarianteInactivaEsFallaDefinitiva()
    {
        var p = Pagado();
        typeof(Variante).GetProperty(nameof(Variante.Activa))!.SetValue(_variante, false);
        return FallaDefinitiva(p, "variante");
    }

    [Fact]
    public Task UnDomicilioRechazadoPorPrintfulEsFallaDefinitivaConElMotivo()
    {
        _printful.FalloAlCrear = new PedidoRechazadoException("Recipient: invalid zip");
        return FallaDefinitiva(Pagado(), "invalid zip");
    }

    [Fact]
    public async Task PrintfulCaidoEsFallaTemporalSinBorrador()
    {
        _printful.FalloAlCrear = new ExcepcionCasoDeUso(ErrorUniforme.ProveedorFallo("c"));

        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => Ejecutar(Pagado()));
        Assert.Empty(_borradores.Borradores);
    }

    [Fact]
    public async Task RepetirNoCreaOtroBorrador()
    {
        var p = Pagado();
        await Ejecutar(p);

        Assert.Equal(ResultadoBorrador.Creado, (await Ejecutar(p)).Resultado);
        Assert.Single(_printful.Creaciones);
    }

    [Theory]
    [InlineData(false)] // el proveedor ya lo tenía
    [InlineData(true)]  // lo rechaza como repetido justo después de que otra instancia lo creó
    public async Task SiPrintfulYaTieneElExternalIdSeReutiliza(bool aparecePorElRechazo)
    {
        var p = Pagado();
        if (aparecePorElRechazo) (_printful.FalloAlCrear, _printful.GuardaAunqueFalle) = (new PedidoRechazadoException("external_id repetido"), true);
        else _printful.Remotos[p.Id.ToString("N")] = new("555", "draft");

        Assert.Equal(ResultadoBorrador.Creado, (await Ejecutar(p)).Resultado);
        Assert.Equal(aparecePorElRechazo ? 1 : 0, _printful.Creaciones.Count);
        Assert.Equal(EstadoBorrador.Creado, _borradores.Borradores.Single().Estado);
    }

    [Fact]
    public Task UnPedidoCanceladoEnPrintfulEsFallaDefinitiva()
    {
        var p = Pagado();
        _printful.Remotos[p.Id.ToString("N")] = new("555", "canceled");
        return FallaDefinitiva(p, "cancelado");
    }

    [Fact]
    public async Task ConLaBanderaEncendidaConfirmaYPasaAProduccionUnaSolaVez()
    {
        var p = Pagado();

        Assert.Equal(ResultadoBorrador.Confirmado, (await Ejecutar(p, true)).Resultado);
        await Ejecutar(p, true);

        Assert.Single(_printful.Confirmaciones);
        Assert.Equal(EstadoPedido.EnProduccion, p.Estado);
        Assert.Equal(EstadoBorrador.Confirmado, _borradores.Borradores.Single().Estado);
    }

    [Fact]
    public async Task SiLaConfirmacionFallaQuedaElBorradorYElPedidoPagadoYElReintentoNoLoDuplica()
    {
        var p = Pagado();
        _printful.FalloAlConfirmar = new ExcepcionCasoDeUso(ErrorUniforme.ProveedorFallo("c"));
        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(() => Ejecutar(p, true));
        Assert.Equal((EstadoPedido.Pagado, EstadoBorrador.Creado), (p.Estado, _borradores.Borradores.Single().Estado));

        _printful.FalloAlConfirmar = null;
        await Ejecutar(p, true);

        Assert.Single(_printful.Creaciones);
        Assert.Equal(EstadoPedido.EnProduccion, p.Estado);
    }

    [Fact]
    public async Task SiPrintfulYaLoTeniaConfirmadoNoSeVuelveAConfirmar()
    {
        var p = Pagado();
        _printful.Remotos[p.Id.ToString("N")] = new("555", "pending");

        await Ejecutar(p, true);

        Assert.Empty(_printful.Confirmaciones);
        Assert.Equal(EstadoPedido.EnProduccion, p.Estado);
    }
}
