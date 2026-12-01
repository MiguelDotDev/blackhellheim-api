using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Pruebas.Dobles;
using BlackHellHeim.Pruebas.Precios;
using Xunit;

namespace BlackHellHeim.Pruebas.Carritos;

/// <summary>T007, T010 y T012: casos de uso del carrito con repositorio y motor de precios dobles.</summary>
public class CarritosCasosDeUsoPruebas
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly RepositorioCarritosEnMemoria _repo = new();
    private readonly CalculadoraPreciosFalsa _precios = new();
    private readonly OpcionesCarrito _opciones = new();
    private readonly Guid _usuario = Guid.NewGuid();
    private readonly ContextoEjecucionFalso _contexto = new() { IdCorrelacion = "corr" };

    private ManejadorFijarLineaCarrito Fijar() => new(_repo, _precios, _opciones, new RelojFijo(Ahora), _contexto);

    private ManejadorFusionarCarrito Fusionar() => new(_repo, _precios, _opciones, new RelojFijo(Ahora), _contexto);

    private ManejadorObtenerCarrito Obtener() => new(_repo, _precios, _contexto);

    private (RepositorioCarritosEnMemoria.DisenoFalso D, RepositorioCarritosEnMemoria.VarianteFalsa V) Par(string slug, string talla = "M", decimal costo = 10m)
    {
        var d = _repo.Disenos.FirstOrDefault(x => x.Slug == slug) ?? _repo.AgregarDiseno(slug);
        var v = _repo.AgregarVariante("Black", talla, costo);
        _repo.Relacionar(d, v);
        return (d, v);
    }

    private ValueTask<ResultadoCasoDeUso<CarritoDto>> Poner(string slug, Guid variante, int cantidad) =>
        Fijar().Handle(new FijarLineaCarritoComando(_usuario, slug, variante, cantidad), default);

    private static ErrorUniforme Falla<T>(ResultadoCasoDeUso<T> r)
    {
        Assert.False(r.EsExito);
        return r.Error!;
    }

    // --- FijarLineaCarrito ---
    [Fact]
    public async Task FijarCreaLaLineaConPrecioYSubtotalDelServidor()
    {
        var (d, v) = Par("calavera", costo: 10m);

        var r = await Poner(d.Slug, v.Id, 3);

        Assert.True(r.EsExito);
        var linea = Assert.Single(r.Valor!.Lineas);
        Assert.Equal((d.Slug, v.Id, "Black", "M", 3, true), (linea.DisenoSlug, linea.VarianteId, linea.Color, linea.Talla, linea.Cantidad, linea.Disponible));
        Assert.Equal(200m, linea.PrecioUnitarioMxn);
        Assert.Equal(600m, linea.SubtotalMxn);
        Assert.Equal(600m, r.Valor.TotalMxn);
    }

    [Fact]
    public async Task FijarDeNuevoActualizaLaCantidadYCeroLaElimina()
    {
        var (d, v) = Par("calavera");
        await Poner(d.Slug, v.Id, 2);

        var actualizada = await Poner(d.Slug, v.Id, 5);
        var eliminada = await Poner(d.Slug, v.Id, 0);

        Assert.Equal(5, Assert.Single(actualizada.Valor!.Lineas).Cantidad);
        Assert.Empty(eliminada.Valor!.Lineas);
        Assert.Equal(0m, eliminada.Valor.TotalMxn);
    }

    [Fact]
    public async Task CantidadCeroDeUnaLineaQueNoExistiaDa200ConElCarritoSinCambios()
    {
        var (d, v) = Par("calavera");
        var (d2, v2) = Par("lobo");
        await Poner(d2.Slug, v2.Id, 1);

        var r = await Poner(d.Slug, v.Id, 0);

        Assert.True(r.EsExito);
        Assert.Single(r.Valor!.Lineas);
    }

    [Fact]
    public async Task UnaLineaNoDisponibleSePuedeEliminarAunqueElDisenoYaNoEsteTrasPublicado()
    {
        var (d, v) = Par("calavera");
        await Poner(d.Slug, v.Id, 1);
        _repo.Despublicar(d);

        var r = await Poner(d.Slug, v.Id, 0);

        Assert.True(r.EsExito);
        Assert.Empty(r.Valor!.Lineas);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void LaCantidadFueraDeRangoFallaLaValidacion(int cantidad)
    {
        var errores = new ValidadorFijarLineaCarrito(_opciones).Validar(new FijarLineaCarritoComando(_usuario, "x", Guid.NewGuid(), cantidad));

        Assert.Contains(errores, e => e.Campo == "cantidad");
    }

    [Fact]
    public void LaCantidadAusenteFallaLaValidacionYLosLimitesValidosPasan()
    {
        var v = new ValidadorFijarLineaCarrito(_opciones);

        Assert.Contains(v.Validar(new FijarLineaCarritoComando(_usuario, "x", Guid.NewGuid(), null)), e => e.Campo == "cantidad");
        Assert.Empty(v.Validar(new FijarLineaCarritoComando(_usuario, "x", Guid.NewGuid(), 0)));
        Assert.Empty(v.Validar(new FijarLineaCarritoComando(_usuario, "x", Guid.NewGuid(), 10)));
    }

    [Fact]
    public async Task UnDisenoInexistenteDa400()
    {
        var v = _repo.AgregarVariante();

        var e = Falla(await Poner("no-existe", v.Id, 1));

        Assert.Equal(TipoError.Validacion, e.Tipo);
        Assert.Contains("disenoSlug", e.Campos!.Keys);
    }

    [Fact]
    public async Task UnDisenoNoPublicadoDa400()
    {
        var d = _repo.AgregarDiseno("borrador", publicado: false);
        var v = _repo.AgregarVariante();
        _repo.Relacionar(d, v);

        var e = Falla(await Poner(d.Slug, v.Id, 1));

        Assert.Equal(TipoError.Validacion, e.Tipo);
        Assert.Contains("disenoSlug", e.Campos!.Keys);
    }

    [Fact]
    public async Task UnaVarianteInexistenteDa400()
    {
        var d = _repo.AgregarDiseno("calavera");

        var e = Falla(await Poner(d.Slug, Guid.NewGuid(), 1));

        Assert.Equal(TipoError.Validacion, e.Tipo);
        Assert.Contains("varianteId", e.Campos!.Keys);
    }

    [Fact]
    public async Task UnaVarianteInactivaDa400()
    {
        var (d, v) = Par("calavera");
        _repo.Desactivar(v);

        var e = Falla(await Poner(d.Slug, v.Id, 1));

        Assert.Equal(TipoError.Validacion, e.Tipo);
        Assert.Contains("varianteId", e.Campos!.Keys);
    }

    [Fact]
    public async Task UnaVarianteQueNoPerteneceAlDisenoDa400()
    {
        var d = _repo.AgregarDiseno("calavera");
        var ajena = _repo.AgregarVariante(); // existe y está activa, pero no está relacionada con el diseño

        var e = Falla(await Poner(d.Slug, ajena.Id, 1));

        Assert.Equal(TipoError.Validacion, e.Tipo);
        Assert.Contains("varianteId", e.Campos!.Keys);
        Assert.Empty(_repo.Carritos);
    }

    [Fact]
    public async Task ElMismoVarianteIdEnDosDisenosSonDosLineas()
    {
        var a = _repo.AgregarDiseno("calavera");
        var b = _repo.AgregarDiseno("lobo");
        var v = _repo.AgregarVariante();
        _repo.Relacionar(a, v);
        _repo.Relacionar(b, v);
        await Poner(a.Slug, v.Id, 1);

        var r = await Poner(b.Slug, v.Id, 2);

        Assert.Equal(2, r.Valor!.Lineas.Count);
        Assert.Equal([1, 2], r.Valor.Lineas.Select(l => l.Cantidad).Order());
    }

    [Fact]
    public async Task LaLineaVeintiunaDa400()
    {
        for (var i = 0; i < 20; i++)
        {
            var (d, v) = Par("d" + i);
            Assert.True((await Poner(d.Slug, v.Id, 1)).EsExito);
        }

        var (d21, v21) = Par("d21");
        var e = Falla(await Poner(d21.Slug, v21.Id, 1));

        Assert.Equal(TipoError.Validacion, e.Tipo);
        Assert.Equal(20, _repo.Carritos[_usuario].Lineas.Count);
    }

    [Fact]
    public async Task ElSlugSeNormalizaAMinusculasYSinEspacios()
    {
        var (d, v) = Par("calavera");

        var r = await Poner("  Calavera ", v.Id, 1);

        Assert.True(r.EsExito);
        Assert.Equal(d.Slug, r.Valor!.Lineas.Single().DisenoSlug);
    }

    [Fact]
    public async Task SiOtraPeticionGanaLaCarreraSeReintentaYSeGuarda()
    {
        var (d, v) = Par("calavera");
        _repo.ConflictosPendientes = 1;

        var r = await Poner(d.Slug, v.Id, 2);

        Assert.True(r.EsExito);
        Assert.Equal(1, _repo.Guardados);
    }

    [Fact]
    public async Task SiElConflictoPersisteDa409SinGuardar()
    {
        var (d, v) = Par("calavera");
        _repo.ConflictosPendientes = 99;

        var e = Falla(await Poner(d.Slug, v.Id, 2));

        Assert.Equal(TipoError.Conflicto, e.Tipo);
        Assert.Equal(0, _repo.Guardados);
    }

    // --- ObtenerCarrito / Vaciar ---
    [Fact]
    public async Task UnCarritoVacioDevuelveListaVaciaYTotalCeroSinNecesitarTipoDeCambio()
    {
        _precios.HayTipoCambio = false;

        var r = await Obtener().Handle(new ObtenerCarritoQuery(_usuario), default);

        Assert.True(r.EsExito);
        Assert.Empty(r.Valor!.Lineas);
        Assert.Equal(0m, r.Valor.TotalMxn);
    }

    [Fact]
    public async Task UnaVarianteDesactivadaDespuesQuedaNoDisponibleSinPrecioYNoSumaAlTotal()
    {
        var (d, v) = Par("calavera", costo: 10m);
        var (d2, v2) = Par("lobo", costo: 20m);
        await Poner(d.Slug, v.Id, 1);
        await Poner(d2.Slug, v2.Id, 1);
        _repo.Desactivar(v);

        var r = await Obtener().Handle(new ObtenerCarritoQuery(_usuario), default);

        var caida = r.Valor!.Lineas.Single(l => l.VarianteId == v.Id);
        Assert.False(caida.Disponible);
        Assert.Null(caida.PrecioUnitarioMxn);
        Assert.Null(caida.SubtotalMxn);
        Assert.Equal(400m, r.Valor.TotalMxn);
    }

    [Fact]
    public async Task UnDisenoDespublicadoDespuesTambienQuedaNoDisponible()
    {
        var (d, v) = Par("calavera");
        await Poner(d.Slug, v.Id, 1);
        _repo.Despublicar(d);

        var r = await Obtener().Handle(new ObtenerCarritoQuery(_usuario), default);

        Assert.False(r.Valor!.Lineas.Single().Disponible);
        Assert.Equal(0m, r.Valor.TotalMxn);
    }

    [Fact]
    public async Task VaciarDejaElCarritoSinLineas()
    {
        var (d, v) = Par("calavera");
        await Poner(d.Slug, v.Id, 1);

        var r = await new ManejadorVaciarCarrito(_repo).Handle(new VaciarCarritoComando(_usuario), default);
        var despues = await Obtener().Handle(new ObtenerCarritoQuery(_usuario), default);

        Assert.True(r.EsExito);
        Assert.Empty(despues.Valor!.Lineas);
    }

    // --- T012: el servidor decide el precio ---
    [Fact]
    public async Task SinTipoDeCambioFijarYObtenerDan503SinPreciosInventados()
    {
        var (d, v) = Par("calavera");
        await Poner(d.Slug, v.Id, 1);
        _precios.HayTipoCambio = false;

        var alFijar = Falla(await Poner(d.Slug, v.Id, 4));
        var alConsultar = Falla(await Obtener().Handle(new ObtenerCarritoQuery(_usuario), default));

        Assert.Equal(("tipo_cambio_no_disponible", TipoError.NoDisponible), (alFijar.Codigo, alFijar.Tipo));
        Assert.Equal("tipo_cambio_no_disponible", alConsultar.Codigo);
        Assert.Equal(1, _repo.Carritos[_usuario].Lineas.Single().Cantidad); // el 503 no cambió nada
    }

    [Fact]
    public async Task CadaLineaDevueltaTraeElPrecioCalculadoPorElMotorYElTotalEsLaSuma()
    {
        var (d, v) = Par("calavera", costo: 10m);
        var (d2, v2) = Par("lobo", "L", costo: 15.5m);
        await Poner(d.Slug, v.Id, 2);

        var r = await Poner(d2.Slug, v2.Id, 3);

        Assert.All(r.Valor!.Lineas, l => Assert.Equal(_repo.Variantes[l.VarianteId].CostoBaseUsd * 20m, l.PrecioUnitarioMxn));
        Assert.Equal(r.Valor.Lineas.Sum(l => l.SubtotalMxn), r.Valor.TotalMxn);
        Assert.Equal(400m + 930m, r.Valor.TotalMxn);
        Assert.Equal(2, _precios.Preparaciones); // una sola preparación del motor por solicitud
    }

    // --- FusionarCarrito ---
    private static LineaFusionSolicitud L(string slug, Guid variante, int cantidad) => new(slug, variante, cantidad);

    [Fact]
    public async Task FusionarSumaConTopeDeDiezYAgregaLasLineasNuevas()
    {
        var (d, v) = Par("calavera");
        var (d2, v2) = Par("lobo");
        await Poner(d.Slug, v.Id, 7);

        var r = await Fusionar().Handle(new FusionarCarritoComando(_usuario, [L(d.Slug, v.Id, 6), L(d2.Slug, v2.Id, 2)]), default);

        Assert.True(r.EsExito);
        Assert.Empty(r.Valor!.Omitidas);
        Assert.Equal(10, r.Valor.Carrito.Lineas.Single(l => l.VarianteId == v.Id).Cantidad);
        Assert.Equal(2, r.Valor.Carrito.Lineas.Single(l => l.VarianteId == v2.Id).Cantidad);
    }

    [Fact]
    public async Task FusionarConservaLasValidasYInformaTodasLasOmitidasConSuMotivo()
    {
        var (d, v) = Par("calavera");
        var (dBorrador, vBorrador) = (_repo.AgregarDiseno("borrador", publicado: false), _repo.AgregarVariante());
        _repo.Relacionar(dBorrador, vBorrador);
        var ajena = _repo.AgregarVariante();

        var r = await Fusionar().Handle(new FusionarCarritoComando(_usuario,
        [
            L(d.Slug, v.Id, 2),
            L("no-existe", v.Id, 1),
            L(dBorrador.Slug, vBorrador.Id, 1),
            L(d.Slug, Guid.NewGuid(), 1),
            L(d.Slug, ajena.Id, 1),
            L(d.Slug, v.Id, 0),
            L(d.Slug, v.Id, 11)
        ]), default);

        Assert.True(r.EsExito);
        Assert.Equal(2, r.Valor!.Carrito.Lineas.Single().Cantidad);
        Assert.Equal(6, r.Valor.Omitidas.Count);
        Assert.All(r.Valor.Omitidas, o => Assert.False(string.IsNullOrWhiteSpace(o.Motivo)));
        Assert.Equal(["no-existe", "borrador", "calavera", "calavera", "calavera", "calavera"], r.Valor.Omitidas.Select(o => o.DisenoSlug));
    }

    [Fact]
    public async Task FusionarUnCarritoVacioDevuelveElDelServidorSinCambios()
    {
        var (d, v) = Par("calavera");
        await Poner(d.Slug, v.Id, 3);

        var r = await Fusionar().Handle(new FusionarCarritoComando(_usuario, []), default);

        Assert.Equal(3, r.Valor!.Carrito.Lineas.Single().Cantidad);
        Assert.Empty(r.Valor.Omitidas);
    }

    [Fact]
    public async Task FusionarDosVecesElMismoContenidoSuma()
    {
        var (d, v) = Par("calavera");
        var comando = new FusionarCarritoComando(_usuario, [L(d.Slug, v.Id, 2)]);

        await Fusionar().Handle(comando, default);
        var r = await Fusionar().Handle(comando, default);

        Assert.Equal(4, r.Valor!.Carrito.Lineas.Single().Cantidad);
    }

    [Fact]
    public async Task FusionarSumaLasLineasRepetidasDentroDeLaMismaSolicitud()
    {
        var (d, v) = Par("calavera");

        var r = await Fusionar().Handle(new FusionarCarritoComando(_usuario, [L(d.Slug, v.Id, 2), L(d.Slug, v.Id, 3)]), default);

        Assert.Equal(5, r.Valor!.Carrito.Lineas.Single().Cantidad);
    }

    [Fact]
    public async Task FusionarOmiteLasLineasNuevasQueExcederianElLimiteDeVeinteLineas()
    {
        for (var i = 0; i < 20; i++)
        {
            var (d, v) = Par("d" + i);
            await Poner(d.Slug, v.Id, 1);
        }

        var (extra, vExtra) = Par("extra");
        var existente = _repo.Carritos[_usuario].Lineas.First();
        var slugExistente = _repo.Disenos.First(x => x.Id == existente.DisenoId).Slug;
        var r = await Fusionar().Handle(new FusionarCarritoComando(_usuario, [L(extra.Slug, vExtra.Id, 1), L(slugExistente, existente.VarianteId, 1)]), default);

        Assert.True(r.EsExito);
        Assert.Equal(20, r.Valor!.Carrito.Lineas.Count);
        Assert.Equal("extra", Assert.Single(r.Valor.Omitidas).DisenoSlug);
        Assert.Equal(2, r.Valor.Carrito.Lineas.Single(l => l.VarianteId == existente.VarianteId).Cantidad);
    }

    [Fact]
    public void MasDeVeinteLineasEnLaSolicitudOUnaListaAusenteFallanLaValidacion()
    {
        var v = new ValidadorFusionarCarrito(_opciones);
        var veintiuna = Enumerable.Range(0, 21).Select(_ => L("x", Guid.NewGuid(), 1)).ToList();

        Assert.Contains(v.Validar(new FusionarCarritoComando(_usuario, veintiuna)), e => e.Campo == "lineas");
        Assert.Contains(v.Validar(new FusionarCarritoComando(_usuario, null)), e => e.Campo == "lineas");
        Assert.Empty(v.Validar(new FusionarCarritoComando(_usuario, veintiuna.Take(20).ToList())));
    }

    [Fact]
    public async Task FusionarSinTipoDeCambioDa503YNoCambiaElCarrito()
    {
        var (d, v) = Par("calavera");
        _precios.HayTipoCambio = false;

        var e = Falla(await Fusionar().Handle(new FusionarCarritoComando(_usuario, [L(d.Slug, v.Id, 2)]), default));

        Assert.Equal("tipo_cambio_no_disponible", e.Codigo);
        Assert.Empty(_repo.Carritos);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(20, 0)]
    [InlineData(20, 11)]
    public void LasOpcionesFueraDeRangoImpidenArrancar(int maxLineas, int maxCantidad)
    {
        var o = new OpcionesCarrito { MaxLineas = maxLineas, MaxCantidad = maxCantidad };

        Assert.Throws<InvalidOperationException>(o.Validar);
    }

    [Fact]
    public void LasOpcionesPorDefectoSonValidas() => new OpcionesCarrito().Validar();
}
