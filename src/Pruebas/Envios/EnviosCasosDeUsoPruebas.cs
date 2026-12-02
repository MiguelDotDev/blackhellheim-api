using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Pruebas.Dobles;
using Xunit;

namespace BlackHellHeim.Pruebas.Envios;

/// <summary>T006 y T009: cotizar el envío con repositorio, Printful, tipo de cambio y caché dobles (nunca red real).</summary>
public class EnviosCasosDeUsoPruebas
{
    private readonly RepositorioCarritosEnMemoria _repo = new();
    private readonly ProveedorEnviosFalso _proveedor = new();
    private readonly CalculadoraPreciosFalsa _precios = new();
    private readonly CacheCotizacionesFalsa _cache = new();
    private readonly OpcionesEnvio _opciones = new();
    private readonly ContextoEjecucionFalso _contexto = new() { IdCorrelacion = "corr" };

    private ManejadorCotizarEnvio Manejador() => new(_repo, _proveedor, _precios, _cache, _opciones, _contexto);

    private static DomicilioEnvioSolicitud Domicilio(string cp = "06600") => new("Ciudad de México", cp, "Ciudad de México");

    private (RepositorioCarritosEnMemoria.DisenoFalso D, RepositorioCarritosEnMemoria.VarianteFalsa V) Par(string slug, string talla = "M")
    {
        var d = _repo.Disenos.FirstOrDefault(x => x.Slug == slug) ?? _repo.AgregarDiseno(slug);
        var v = _repo.AgregarVariante("Black", talla);
        _repo.Relacionar(d, v);
        return (d, v);
    }

    private static LineaCotizarSolicitud L(string slug, Guid variante, int cantidad) => new(slug, variante, cantidad);

    private static CotizarEnvioComando Pedir(DomicilioEnvioSolicitud domicilio, params LineaCotizarSolicitud[] lineas) =>
        new(new CotizarEnvioSolicitud { Domicilio = domicilio, Lineas = lineas });

    private static ErrorUniforme Falla<T>(BlackHellHeim.Aplicacion.Comun.CasosDeUso.ResultadoCasoDeUso<T> r)
    {
        Assert.False(r.EsExito);
        return r.Error!;
    }

    // --- Éxito y conversión ---
    [Fact]
    public async Task DevuelveLosMetodosConDiasYCostoMxnEnteroDelServidor()
    {
        var (d, v) = Par("calavera");

        var r = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 2)), default);

        var m = Assert.Single(r.Valor!);
        Assert.Equal(("STANDARD", "Envío estándar", 3, 7), (m.Id, m.Nombre, m.DiasMinimos, m.DiasMaximos));
        Assert.Equal(179, m.CostoMxn); // 8.95 × 20 = 179
    }

    [Theory]
    [InlineData("8.95", "20", "0", 179)]
    [InlineData("8.96", "20", "0", 180)] // 179.2 sube al peso entero
    [InlineData("8.95", "19.5", "0.03", 180)] // 8.95 × 19.5 × 1.03 = 179.76…
    [InlineData("10.00", "20", "0.05", 210)] // exacto: no sube un peso de más
    public async Task ElCostoEsElCeilDelImporteConTipoDeCambioYColchon(string importe, string tipoCambio, string colchon, int esperado)
    {
        var (d, v) = Par("calavera");
        _proveedor.Tarifas[0] = _proveedor.Tarifas[0] with { Importe = decimal.Parse(importe, System.Globalization.CultureInfo.InvariantCulture) };
        _precios.TipoCambio = decimal.Parse(tipoCambio, System.Globalization.CultureInfo.InvariantCulture);
        _precios.Colchon = decimal.Parse(colchon, System.Globalization.CultureInfo.InvariantCulture);

        var r = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);

        Assert.Equal(esperado, r.Valor![0].CostoMxn);
    }

    [Fact]
    public async Task ElClienteNoEnviaMontosYLaSolicitudAlProveedorLlevaIdsDeProveedorPaisMexicoYCodigoPostal()
    {
        var (d, v) = Par("calavera");
        _repo.IdsProveedor[v.Id] = 4012;

        await Manejador().Handle(Pedir(Domicilio("44100"), L(d.Slug, v.Id, 3)), default);

        var s = Assert.Single(_proveedor.Solicitudes);
        Assert.Equal(("MX", "44100"), (s.Pais, s.CodigoPostal));
        Assert.Equal(new LineaCotizacion(4012, 3), Assert.Single(s.Lineas));
    }

    [Fact]
    public async Task ElMismoVarianteIdEnDosDisenosSeCotizaComoDosLineas()
    {
        var (d1, v) = Par("calavera");
        var d2 = _repo.AgregarDiseno("luna");
        _repo.Relacionar(d2, v);

        var r = await Manejador().Handle(Pedir(Domicilio(), L(d1.Slug, v.Id, 1), L(d2.Slug, v.Id, 2)), default);

        Assert.True(r.EsExito);
        Assert.Equal(2, Assert.Single(_proveedor.Solicitudes).Lineas.Count);
    }

    [Fact]
    public async Task LaMismaParejaRepetidaSumaSusCantidades()
    {
        var (d, v) = Par("calavera");

        await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 2), L(" CALAVERA ", v.Id, 3)), default);

        Assert.Equal(5, Assert.Single(Assert.Single(_proveedor.Solicitudes).Lineas).Cantidad);
    }

    // --- Aviso aduanal ---
    [Fact]
    public async Task ElAvisoAduanalLlevaElTextoPorOmisionYEsNullSiSeApaga()
    {
        var (d, v) = Par("calavera");
        var con = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);
        _opciones.AvisoAduanal = false;
        _cache.Entradas.Clear();
        var sin = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);

        Assert.Equal(OpcionesEnvio.TextoAviso, con.Valor![0].AvisoAduanal);
        Assert.Null(sin.Valor![0].AvisoAduanal);
    }

    // --- Caché ---
    [Fact]
    public async Task UnaCotizacionRepetidaNoVuelveAPrintfulYGuardaCincoMinutos()
    {
        var (d, v) = Par("calavera");
        var pedido = Pedir(Domicilio(), L(d.Slug, v.Id, 1));

        var primera = await Manejador().Handle(pedido, default);
        var segunda = await Manejador().Handle(pedido, default);

        Assert.Single(_proveedor.Solicitudes);
        Assert.Equal(primera.Valor, segunda.Valor);
        Assert.Equal(TimeSpan.FromMinutes(5), Assert.Single(_cache.Entradas.Values).Duracion);
    }

    [Fact]
    public async Task OtroCodigoPostalOOtraCantidadNoReutilizanLaCotizacion()
    {
        var (d, v) = Par("calavera");

        await Manejador().Handle(Pedir(Domicilio("06600"), L(d.Slug, v.Id, 1)), default);
        await Manejador().Handle(Pedir(Domicilio("44100"), L(d.Slug, v.Id, 1)), default);
        await Manejador().Handle(Pedir(Domicilio("44100"), L(d.Slug, v.Id, 2)), default);

        Assert.Equal(3, _proveedor.Solicitudes.Count);
    }

    [Fact]
    public async Task ElOrdenDeLasLineasNoCambiaLaHuella()
    {
        var (d, v1) = Par("calavera", "S");
        var (_, v2) = Par("calavera", "L");

        await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v1.Id, 1), L(d.Slug, v2.Id, 1)), default);
        await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v2.Id, 1), L(d.Slug, v1.Id, 1)), default);

        Assert.Single(_proveedor.Solicitudes);
    }

    [Fact]
    public async Task SinCacheConfiguradaSiempreConsultaAPrintful()
    {
        var (d, v) = Par("calavera");
        _opciones.MinutosCache = 0;

        await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);
        await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);

        Assert.Equal(2, _proveedor.Solicitudes.Count);
        Assert.Empty(_cache.Entradas);
    }

    [Fact]
    public async Task UnaFallaDelProveedorNoSeGuardaEnLaCache()
    {
        var (d, v) = Par("calavera");
        _proveedor.Falla = new ExcepcionCasoDeUso(ErrorUniforme.ProveedorFallo("corr"));

        await Assert.ThrowsAsync<ExcepcionCasoDeUso>(async () => await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default));

        Assert.Empty(_cache.Entradas);
    }

    // --- Lista vacía ---
    [Fact]
    public async Task SinMetodosParaElDomicilioDevuelveListaVacia()
    {
        var (d, v) = Par("calavera");
        _proveedor.Tarifas.Clear();

        var r = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);

        Assert.True(r.EsExito);
        Assert.Empty(r.Valor!);
    }

    // --- Validación de catálogo: 400 antes de llamar a Printful (CE-003) ---
    public static TheoryData<string> Rechazos => new()
    {
        "inexistente", "no_publicado", "variante_inexistente", "variante_inactiva", "otro_diseno"
    };

    [Theory]
    [MemberData(nameof(Rechazos))]
    public async Task UnaLineaInvalidaSeRechazaConValidacionSinLlamarAPrintful(string caso)
    {
        var (d, v) = Par("calavera");
        var linea = caso switch
        {
            "inexistente" => new LineaCotizarSolicitud("no-existe", v.Id, 1),
            "no_publicado" => Despublicada(d, v),
            "variante_inexistente" => new LineaCotizarSolicitud(d.Slug, Guid.NewGuid(), 1),
            "variante_inactiva" => Inactiva(d, v),
            _ => new LineaCotizarSolicitud(_repo.AgregarDiseno("otro").Slug, v.Id, 1) // la variante no pertenece a ese diseño
        };

        var r = await Manejador().Handle(Pedir(Domicilio(), linea), default);

        var e = Falla(r);
        Assert.Equal(TipoError.Validacion, e.Tipo);
        Assert.StartsWith("lineas[0].", Assert.Single(e.Campos!).Key);
        Assert.Empty(_proveedor.Solicitudes);
        Assert.Empty(_cache.Entradas);
    }

    private LineaCotizarSolicitud Despublicada(RepositorioCarritosEnMemoria.DisenoFalso d, RepositorioCarritosEnMemoria.VarianteFalsa v)
    {
        _repo.Despublicar(d);
        return new(d.Slug, v.Id, 1);
    }

    private LineaCotizarSolicitud Inactiva(RepositorioCarritosEnMemoria.DisenoFalso d, RepositorioCarritosEnMemoria.VarianteFalsa v)
    {
        _repo.Desactivar(v);
        return new(d.Slug, v.Id, 1);
    }

    // --- Validador de la solicitud ---
    private static IReadOnlyList<ErrorCampo> Validar(CotizarEnvioSolicitud s) => new ValidadorCotizarEnvio(new OpcionesCarrito()).Validar(new CotizarEnvioComando(s));

    private static LineaCotizarSolicitud[] Lineas(int n) =>
        [.. Enumerable.Range(0, n).Select(i => new LineaCotizarSolicitud("calavera", Guid.NewGuid(), 1))];

    [Fact]
    public void UnaSolicitudCompletaEsValida() =>
        Assert.Empty(Validar(new() { Domicilio = Domicilio(), Lineas = Lineas(20) }));

    [Theory]
    [InlineData("0660")]
    [InlineData("066000")]
    [InlineData("0660A")]
    [InlineData("06 00")]
    [InlineData("٠٦٦٠٠")] // dígitos árabes: Char.IsDigit los aceptaría
    [InlineData("")]
    [InlineData(null)]
    public void UnCodigoPostalQueNoSeaDeCincoDigitosEsInvalido(string? cp)
    {
        var errores = Validar(new() { Domicilio = Domicilio(cp!), Lineas = Lineas(1) });

        Assert.Equal("domicilio.codigoPostal", Assert.Single(errores).Campo);
    }

    [Fact]
    public void ElDomicilioIncompletoReportaCadaCampoFaltante()
    {
        var errores = Validar(new() { Domicilio = new(null, null, " "), Lineas = Lineas(1) });
        Assert.Equal(["domicilio.ciudad", "domicilio.codigoPostal"], errores.Select(e => e.Campo));

        Assert.Equal("domicilio", Assert.Single(Validar(new() { Domicilio = null!, Lineas = Lineas(1) })).Campo);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void ElEstadoDelDomicilioEsOpcional(string? estado) =>
        Assert.Empty(Validar(new() { Domicilio = new("Mérida", "97000", estado), Lineas = Lineas(1) }));

    [Theory]
    [InlineData("STANDARD", "Flat Rate (Estimated delivery: May 19–24)", "Envío estándar")]
    [InlineData("STANDARD_CARBON_OFFSET", "Flat Rate - Carbon offset (Estimated delivery: May 19–24)", "Envío estándar con compensación de CO₂")]
    [InlineData("EXPRESS", "Express (Estimated delivery: May 15–16) ", "Express")]
    [InlineData("OTRO", "Sin fecha", "Sin fecha")]
    public async Task ElNombreDelMetodoSeTraduceYNuncaLlevaTextoDeFecha(string id, string nombreProveedor, string esperado)
    {
        var (d, v) = Par("calavera");
        _proveedor.Tarifas.Clear();
        _proveedor.Tarifas.Add(new(id, nombreProveedor, 8.95m, "USD", 6, 8));

        var r = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);

        var m = Assert.Single(r.Valor!);
        Assert.Equal(esperado, m.Nombre);
        Assert.DoesNotContain("Estimated", m.Nombre);
    }

    [Theory]
    [InlineData(0)] // sin líneas
    [InlineData(21)] // más de 20
    public void SinLineasOConMasDeVeinteEsInvalido(int n) =>
        Assert.Equal("lineas", Assert.Single(Validar(new() { Domicilio = Domicilio(), Lineas = Lineas(n) })).Campo);

    [Fact]
    public void LineasNulasEsInvalido() =>
        Assert.Equal("lineas", Assert.Single(Validar(new() { Domicilio = Domicilio(), Lineas = null })).Campo);

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    [InlineData(-1)]
    public void UnaCantidadFueraDeUnoADiezEsInvalida(int cantidad)
    {
        var errores = Validar(new() { Domicilio = Domicilio(), Lineas = [new("calavera", Guid.NewGuid(), cantidad)] });

        Assert.Equal("lineas[0].cantidad", Assert.Single(errores).Campo);
    }

    [Fact]
    public void UnaLineaSinSlugEsInvalida() =>
        Assert.Equal("lineas[0].disenoSlug", Assert.Single(Validar(new() { Domicilio = Domicilio(), Lineas = [new(" ", Guid.NewGuid(), 1)] })).Campo);

    // --- Fallas (HU 2) ---
    [Fact]
    public async Task SinTipoDeCambioResponde503SinLlamarAPrintful()
    {
        var (d, v) = Par("calavera");
        _precios.HayTipoCambio = false;

        var r = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);

        Assert.Equal(TipoError.NoDisponible, Falla(r).Tipo);
        Assert.Empty(_proveedor.Solicitudes);
    }

    [Fact]
    public async Task SinTipoDeCambioTampocoSirveUnaCotizacionEnCache()
    {
        var (d, v) = Par("calavera");
        await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);
        _precios.HayTipoCambio = false;

        var r = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);

        Assert.Equal(TipoError.NoDisponible, Falla(r).Tipo);
    }

    [Fact]
    public async Task UnaMonedaDistintaDeUsdEsFalloDelProveedorYNuncaUnCostoInventado()
    {
        var (d, v) = Par("calavera");
        _proveedor.Tarifas[0] = _proveedor.Tarifas[0] with { Moneda = "EUR" };

        var r = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);

        Assert.Equal(TipoError.ProveedorFallo, Falla(r).Tipo);
    }

    [Theory]
    [InlineData(TipoError.ProveedorFallo)]
    [InlineData(TipoError.ProveedorSaturado)]
    [InlineData(TipoError.ProveedorTiempoAgotado)]
    public async Task LosErroresDelProveedorSePropaganTalCual(TipoError tipo)
    {
        var (d, v) = Par("calavera");
        _proveedor.Falla = new ExcepcionCasoDeUso(tipo switch
        {
            TipoError.ProveedorSaturado => ErrorUniforme.ProveedorSaturado(30, "corr"),
            TipoError.ProveedorTiempoAgotado => ErrorUniforme.ProveedorTiempoAgotado("corr"),
            _ => ErrorUniforme.ProveedorFallo("corr")
        });

        var ex = await Assert.ThrowsAsync<ExcepcionCasoDeUso>(async () => await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default));

        Assert.Equal(tipo, ex.Error.Tipo);
    }

    [Fact]
    public async Task LasTarifasSeOrdenanDelMasBaratoAlMasCaro()
    {
        var (d, v) = Par("calavera");
        _proveedor.Tarifas.Clear();
        _proveedor.Tarifas.AddRange([new("EXPRESS", "Exprés", 20m, "USD", 1, 2), new("STANDARD", "Estándar", 5m, "USD", 4, 8)]);

        var r = await Manejador().Handle(Pedir(Domicilio(), L(d.Slug, v.Id, 1)), default);

        Assert.Equal(["STANDARD", "EXPRESS"], r.Valor!.Select(m => m.Id));
    }
}
