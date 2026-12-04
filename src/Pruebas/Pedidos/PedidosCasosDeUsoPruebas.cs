using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Carritos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Pruebas.Dobles;
using System.Text.Json;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>T006, T010 y T012: crear, leer, pagar y recalcular pedidos con dobles (nunca Printful, Stripe ni base real).</summary>
public class PedidosCasosDeUsoPruebas
{
    private static readonly Guid Usuaria = Guid.NewGuid();

    private readonly RepositorioCarritosEnMemoria _catalogo = new();
    private readonly RepositorioPedidosEnMemoria _pedidos = new();
    private readonly ProveedorEnviosFalso _proveedor = new();
    private readonly CalculadoraPreciosFalsa _precios = new();
    private readonly CacheCotizacionesFalsa _cache = new();
    private readonly ContextoEjecucionFalso _contexto = new() { IdCorrelacion = "corr" };

    private ManejadorCotizarEnvio Cotizador() => new(_catalogo, _proveedor, _precios, _cache, new OpcionesEnvio(), _contexto);

    private readonly RepositorioCodigosEnMemoria _codigos = new();

    private ManejadorCrearPedido Crear() => new(_pedidos, _catalogo, _precios, Cotizador(), _codigos, new OpcionesCarrito(), TimeProvider.System, _contexto);

    private ManejadorObtenerPedido Obtener() => new(_pedidos, _catalogo, _contexto);

    private ManejadorMarcarPedidoPagado Pagar() => new(_pedidos, new RepositorioPagosEnMemoria(), _catalogo, TimeProvider.System, _contexto);

    private ManejadorRecalcularPedidoPendiente Recalcular() => new(_pedidos, _catalogo, _precios, Cotizador(), TimeProvider.System, _contexto);

    private (RepositorioCarritosEnMemoria.DisenoFalso D, RepositorioCarritosEnMemoria.VarianteFalsa V) Par(string slug, string talla = "M", decimal costo = 10m)
    {
        var d = _catalogo.Disenos.FirstOrDefault(x => x.Slug == slug) ?? _catalogo.AgregarDiseno(slug);
        var v = _catalogo.AgregarVariante("Black", talla, costo);
        _catalogo.Relacionar(d, v);
        return (d, v);
    }

    private static DomicilioSolicitud Dom(string cp = "06600") => new("Ana López", "5512345678", "Calle 1 #2", "Ciudad de México", "Ciudad de México", cp);

    private static CrearPedidoComando Pedir(string? clave, string metodo, DomicilioSolicitud dom, params LineaPedidoSolicitud[] lineas) =>
        new(Usuaria, clave, new CrearPedidoSolicitud { Domicilio = dom, Lineas = lineas, MetodoEnvioId = metodo });

    private static LineaPedidoSolicitud L(string slug, Guid variante, int cantidad) => new(slug, variante, cantidad);

    private static ErrorUniforme Falla<T>(ResultadoCasoDeUso<T> r)
    {
        Assert.False(r.EsExito);
        return r.Error!;
    }

    private async Task<PedidoDto> Creado(string clave = "k1", int cantidad = 2)
    {
        var (d, v) = Par("calavera");
        var r = await Crear().Handle(Pedir(clave, "STANDARD", Dom(), L(d.Slug, v.Id, cantidad)), default);
        return r.Valor!.Pedido;
    }

    private static void Igual(PedidoDto a, PedidoDto b) => Assert.Equal(JsonSerializer.Serialize(a), JsonSerializer.Serialize(b));

    // --- Éxito ---
    [Fact]
    public async Task CreaElPedidoPendienteConMontosDelServidorYUnMensajeCreado()
    {
        var (d, v) = Par("calavera");

        var r = await Crear().Handle(Pedir("k1", "STANDARD", Dom(), L(d.Slug, v.Id, 2)), default);

        Assert.True(r.Valor!.Creado);
        var dto = r.Valor.Pedido;
        Assert.Equal("PendientePago", dto.Estado);
        Assert.Equal(400m, dto.SubtotalMxn); // 10 USD × 20 × 2
        Assert.Equal(179m, dto.EnvioMxn); // 8.95 × 20 recalculado con Printful
        Assert.Equal(579m, dto.TotalMxn);
        Assert.Equal("Envío estándar", dto.MetodoEnvioNombre);
        Assert.Equal(("calavera", v.Id, 2, 200m), (dto.Lineas[0].DisenoSlug, dto.Lineas[0].VarianteId, dto.Lineas[0].Cantidad, dto.Lineas[0].PrecioUnitarioMxn));
        Assert.Equal(Dom(), dto.Domicilio);
        var p = Assert.Single(_pedidos.Pedidos);
        var linea = Assert.Single(p.Lineas);
        Assert.Equal((d.Id, v.Id, 200m), (linea.DisenoId, linea.VarianteId, linea.PrecioUnitarioMxn));
        Assert.Equal("Ciudad de México", p.EstadoDomicilio);
        var m = Assert.Single(_pedidos.Mensajes);
        Assert.Equal("pedido.creado", m.Tipo);
        Assert.Contains(p.Id.ToString(), m.Carga);
    }

    [Fact]
    public async Task ElMismoVarianteIdEnDosDisenosSonDosLineas()
    {
        var calavera = _catalogo.AgregarDiseno("calavera");
        var lobo = _catalogo.AgregarDiseno("lobo");
        var v = _catalogo.AgregarVariante();
        _catalogo.Relacionar(calavera, v);
        _catalogo.Relacionar(lobo, v);

        var r = await Crear().Handle(Pedir("k1", "STANDARD", Dom(), L("calavera", v.Id, 1), L("lobo", v.Id, 1)), default);

        Assert.Equal(2, r.Valor!.Pedido.Lineas.Count);
        Assert.Equal(new[] { calavera.Id, lobo.Id }.Order(), _pedidos.Pedidos[0].Lineas.Select(l => l.DisenoId).Order());
    }

    [Fact]
    public async Task VaciaElCarritoDelServidorSoloEnLaPrimeraCreacion()
    {
        var (d, v) = Par("calavera");
        var carrito = await _catalogo.ObtenerOCrearAsync(Usuaria, default);
        carrito.Fijar(d.Id, v.Id, 2, new LimitesCarrito(20, 10), DateTimeOffset.UnixEpoch);
        await _catalogo.GuardarAsync(carrito, default);
        var cmd = Pedir("k1", "STANDARD", Dom(), L(d.Slug, v.Id, 2));

        await Crear().Handle(cmd, default);
        Assert.False(_catalogo.Carritos.ContainsKey(Usuaria));

        await _catalogo.GuardarAsync(carrito, default); // la clienta vuelve a llenar el carrito y reintenta la misma petición
        var repetida = await Crear().Handle(cmd, default);
        Assert.False(repetida.Valor!.Creado);
        Assert.True(_catalogo.Carritos.ContainsKey(Usuaria));
    }

    /// <summary>HU-31 (T002): huella literal de un pedido sin código, fijada con el código anterior a esa historia. Si cambia, los reintentos en vuelo darían 409.</summary>
    [Fact]
    public async Task LaHuellaDeUnPedidoSinCodigoEsLaDeSiempre()
    {
        var d = _catalogo.AgregarDiseno("calavera");
        var v = new RepositorioCarritosEnMemoria.VarianteFalsa(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Black", "M", 10m, true);
        _catalogo.Variantes[v.Id] = v;
        _catalogo.Relacionar(d, v);

        await Crear().Handle(Pedir("k1", "STANDARD", Dom(), L(d.Slug, v.Id, 2)), default);

        Assert.Equal("0a63ae86d7f43f62ebbf64e39510ff488e526b1bcbb06e441a5fa7e1e28fc800", _pedidos.Pedidos[0].HuellaCuerpo);
    }

    // --- Idempotencia ---
    [Fact]
    public async Task LaRepeticionConLaMismaClaveYCuerpoDevuelveElMismoPedidoSinCrearOtro()
    {
        var (d, v) = Par("calavera");
        var cmd = Pedir("k1", "STANDARD", Dom(), L(d.Slug, v.Id, 2));
        var primero = await Crear().Handle(cmd, default);

        _precios.TipoCambio = 99m; // nada se recalcula al repetir
        var segundo = await Crear().Handle(cmd, default);

        Assert.False(segundo.Valor!.Creado);
        Igual(primero.Valor!.Pedido, segundo.Valor.Pedido);
        Assert.Single(_pedidos.Pedidos);
        Assert.Single(_pedidos.Mensajes);
    }

    [Fact]
    public async Task ElOrdenDeLineasYLasMayusculasDelSlugNoCambianLaHuella()
    {
        var calavera = Par("calavera");
        var lobo = Par("lobo", "L");
        var a = Pedir("k1", "STANDARD", Dom(), L("calavera", calavera.V.Id, 1), L("lobo", lobo.V.Id, 1));
        var b = Pedir("k1", "STANDARD", Dom(), L(" LOBO ", lobo.V.Id, 1), L("Calavera", calavera.V.Id, 1));
        await Crear().Handle(a, default);

        var r = await Crear().Handle(b, default);

        Assert.False(r.Valor!.Creado);
        Assert.Single(_pedidos.Pedidos);
    }

    [Fact]
    public async Task LaMismaClaveConOtroCuerpoEsConflicto()
    {
        var (d, v) = Par("calavera");
        await Crear().Handle(Pedir("k1", "STANDARD", Dom(), L(d.Slug, v.Id, 2)), default);

        var r = await Crear().Handle(Pedir("k1", "STANDARD", Dom(), L(d.Slug, v.Id, 3)), default);

        Assert.Equal(TipoError.Conflicto, Falla(r).Tipo);
        Assert.Single(_pedidos.Pedidos);
    }

    [Fact]
    public async Task LaMismaClaveDeOtraUsuariaEsOtroPedido()
    {
        var (d, v) = Par("calavera");
        var cuerpo = new CrearPedidoSolicitud { Domicilio = Dom(), Lineas = [L(d.Slug, v.Id, 1)], MetodoEnvioId = "STANDARD" };
        await Crear().Handle(new CrearPedidoComando(Usuaria, "k1", cuerpo), default);

        var r = await Crear().Handle(new CrearPedidoComando(Guid.NewGuid(), "k1", cuerpo), default);

        Assert.True(r.Valor!.Creado);
        Assert.Equal(2, _pedidos.Pedidos.Count);
    }

    [Fact]
    public async Task SiOtraPeticionGanaLaCarreraConElMismoCuerpoSeDevuelveSuPedido()
    {
        var (d, v) = Par("calavera");
        var cmd = Pedir("k1", "STANDARD", Dom(), L(d.Slug, v.Id, 2));
        var original = await Crear().Handle(cmd, default);
        var rival = _pedidos.Pedidos[0];
        _pedidos.Pedidos.Clear();
        _pedidos.Mensajes.Clear();
        _pedidos.Rival = rival;

        var r = await Crear().Handle(cmd, default);

        Assert.False(r.Valor!.Creado);
        Assert.Equal(original.Valor!.Pedido.Id, r.Valor.Pedido.Id);
        Assert.Single(_pedidos.Pedidos);
        Assert.Empty(_pedidos.Mensajes); // el mensaje de la perdedora no se escribe
    }

    // --- Código de creadora (HU-31) ---
    private CrearPedidoComando ConCodigo(string? codigo, string clave = "k1", string metodo = "STANDARD")
    {
        var (d, v) = _paraCodigo ??= Par("calavera");
        return new(Usuaria, clave, new CrearPedidoSolicitud { Domicilio = Dom(), Lineas = [L(d.Slug, v.Id, 2)], MetodoEnvioId = metodo, CodigoCreadora = codigo });
    }

    private (RepositorioCarritosEnMemoria.DisenoFalso D, RepositorioCarritosEnMemoria.VarianteFalsa V)? _paraCodigo;

    [Fact]
    public async Task ElPedidoGuardaElCodigoNormalizadoSinCambiarNingunMonto()
    {
        _codigos.Agregar("ANA10");

        var sin = (await Crear().Handle(ConCodigo(null, "sin"), default)).Valor!.Pedido;
        var con = (await Crear().Handle(ConCodigo(" ana10 ", "con"), default)).Valor!.Pedido;

        Assert.Null(sin.CodigoCreadora);
        Assert.Equal("ANA10", con.CodigoCreadora);
        Assert.Equal("ANA10", _pedidos.Pedidos[1].CodigoCreadora);
        Assert.Equal((sin.SubtotalMxn, sin.EnvioMxn, sin.TotalMxn, sin.Lineas[0].PrecioUnitarioMxn), (con.SubtotalMxn, con.EnvioMxn, con.TotalMxn, con.Lineas[0].PrecioUnitarioMxn));
        Assert.Equal(["pedidoId", "usuarioId"], JsonDocument.Parse(_pedidos.Mensajes[1].Carga).RootElement.EnumerateObject().Select(x => x.Name));
    }

    [Theory]
    [InlineData("ANA10", "ANA10", true)] // caso 1
    [InlineData("ANA10", " ana10 ", true)] // 2
    [InlineData("ANA10", "LUZ20", false)] // 3
    [InlineData("ANA10", "NADA1", false)] // 4
    [InlineData("ANA10", null, false)] // 5
    [InlineData(null, "ANA10", false)] // 6
    [InlineData(null, "", true)] // 7
    [InlineData(null, "   ", true)]
    [InlineData("", null, true)]
    public async Task ElCodigoFormaParteDeLaHuellaDeIdempotencia(string? primero, string? segundo, bool mismoPedido)
    {
        _codigos.Agregar("ANA10");
        _codigos.Agregar("LUZ20");
        var a = await Crear().Handle(ConCodigo(primero), default);
        Assert.True(a.Valor!.Creado);

        var b = await Crear().Handle(ConCodigo(segundo), default);

        if (mismoPedido) Assert.Equal((false, a.Valor.Pedido.Id), (b.Valor!.Creado, b.Valor.Pedido.Id));
        else Assert.Equal(TipoError.Conflicto, Falla(b).Tipo);
        Assert.Single(_pedidos.Pedidos);
    }

    [Fact]
    public async Task RepetirTrasDesactivarElCodigoDevuelveElPedidoSinVolverAConsultarlo() // caso 8
    {
        _codigos.Agregar("ANA10");
        await Crear().Handle(ConCodigo("ANA10"), default);
        _codigos.Inactivos.Add("ANA10");
        var consultas = _codigos.Consultas;

        var r = await Crear().Handle(ConCodigo("ANA10"), default);

        Assert.Equal((false, "ANA10"), (r.Valor!.Creado, r.Valor.Pedido.CodigoCreadora));
        Assert.Equal(consultas, _codigos.Consultas);
    }

    [Theory]
    [InlineData("NADA1")]
    [InlineData("BAJA1")]
    public async Task UnCodigoNoDisponibleNoCreaNadaYLaClaveSeReutiliza(string codigo) // caso 9
    {
        _codigos.Agregar("BAJA1");
        _codigos.Inactivos.Add("BAJA1");
        var cmd = ConCodigo(codigo);
        var carrito = await _catalogo.ObtenerOCrearAsync(Usuaria, default);
        await _catalogo.GuardarAsync(carrito, default);

        var error = Falla(await Crear().Handle(cmd, default));

        Assert.Equal(TipoError.Validacion, error.Tipo);
        Assert.Equal(["Ese código no está disponible."], error.Campos!["codigoCreadora"]);
        Assert.Empty(_pedidos.Pedidos);
        Assert.Empty(_pedidos.Mensajes);
        Assert.True(_catalogo.Carritos.ContainsKey(Usuaria));
        Assert.True((await Crear().Handle(ConCodigo(null), default)).Valor!.Creado);
    }

    [Fact]
    public async Task ConUnMetodoDeEnvioInvalidoNoSeRevelaSiElCodigoExiste()
    {
        var error = Falla(await Crear().Handle(ConCodigo("NADA1", metodo: "EXPRESS"), default));

        Assert.Equal(["metodoEnvioId"], error.Campos!.Keys);
        Assert.Equal(0, _codigos.Consultas);
    }

    [Fact]
    public async Task RecalcularYPagarConservanElCodigoAunqueSeDesactive()
    {
        _codigos.Agregar("ANA10");
        var id = (await Crear().Handle(ConCodigo("ANA10"), default)).Valor!.Pedido.Id;
        _codigos.Inactivos.Add("ANA10");
        _precios.TipoCambio = 21m;

        var recalculado = (await Recalcular().Handle(new(id), default)).Valor!;
        var pagado = (await Pagar().Handle(new(id, (long)(recalculado.TotalMxn * 100)), default)).Valor!.Pedido;

        Assert.Equal(("ANA10", "ANA10", "Pagado"), (recalculado.CodigoCreadora, pagado.CodigoCreadora, pagado.Estado));
    }

    [Theory]
    [InlineData("no")]
    [InlineData("ANA 10")]
    public void ElValidadorDelPedidoRechazaUnCodigoMalFormado(string codigo)
    {
        var s = new CrearPedidoSolicitud { Domicilio = Dom(), MetodoEnvioId = "S", Lineas = Valida().Lineas, CodigoCreadora = codigo };

        var error = Assert.Single(Validar("k", s));

        Assert.Equal(("codigoCreadora", "El código tiene de 4 a 20 letras o números."), (error.Campo, error.Mensaje));
    }

    // --- Validación ---
    private static ValidadorCrearPedido Validador() => new(new OpcionesCarrito());

    private static IReadOnlyList<ErrorCampo> Validar(string? clave, CrearPedidoSolicitud s) => Validador().Validar(new CrearPedidoComando(Usuaria, clave, s));

    private static CrearPedidoSolicitud Valida(DomicilioSolicitud? dom = null, string? metodo = "STANDARD", int cantidad = 1, int lineas = 1) => new()
    {
        Domicilio = dom ?? Dom(),
        MetodoEnvioId = metodo,
        Lineas = [.. Enumerable.Range(0, lineas).Select(_ => L("calavera", Guid.NewGuid(), cantidad))]
    };

    [Fact]
    public void UnaSolicitudCompletaEsValida() => Assert.Empty(Validar("clave-1", Valida()));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void SinClaveDeIdempotenciaEsInvalido(string? clave) => Assert.Equal("Idempotency-Key", Assert.Single(Validar(clave, Valida())).Campo);

    [Fact]
    public void UnaClaveDeMasDe64CaracteresEsInvalida()
    {
        Assert.Empty(Validar(new string('k', 64), Valida()));
        Assert.Equal("Idempotency-Key", Assert.Single(Validar(new string('k', 65), Valida())).Campo);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void SinLineasOConMasDeVeinteEsInvalido(int n) => Assert.Equal("lineas", Assert.Single(Validar("k", Valida(lineas: n))).Campo);

    [Fact]
    public void LineasNulasEsInvalido() => Assert.Equal("lineas", Assert.Single(Validar("k", new CrearPedidoSolicitud { Domicilio = Dom(), MetodoEnvioId = "S" })).Campo);

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void UnaCantidadFueraDeRangoEsInvalida(int cantidad) => Assert.Equal("lineas[0].cantidad", Assert.Single(Validar("k", Valida(cantidad: cantidad))).Campo);

    [Fact]
    public void ElDomicilioNuloEsUnSoloError() => Assert.Equal("domicilio", Assert.Single(Validar("k", new CrearPedidoSolicitud { Domicilio = null!, Lineas = Valida().Lineas, MetodoEnvioId = "S" })).Campo);

    [Theory]
    [InlineData("destinatario")]
    [InlineData("telefono")]
    [InlineData("calle")]
    [InlineData("ciudad")]
    [InlineData("estado")]
    [InlineData("codigoPostal")]
    public void CadaCampoDelDomicilioEsObligatorio(string campo)
    {
        var d = campo switch
        {
            "destinatario" => Dom() with { Destinatario = " " },
            "telefono" => Dom() with { Telefono = null },
            "calle" => Dom() with { Calle = "" },
            "ciudad" => Dom() with { Ciudad = null },
            "estado" => Dom() with { Estado = " " }, // aquí el estado sí es obligatorio (HU-30 lo usa para Printful)
            _ => Dom() with { CodigoPostal = null }
        };

        Assert.Equal("domicilio." + campo, Assert.Single(Validar("k", Valida(d))).Campo);
    }

    [Theory]
    [InlineData("0660")]
    [InlineData("0660A")]
    [InlineData("٠٦٦٠٠")]
    public void ElCodigoPostalDebeTenerCincoDigitos(string cp) => Assert.Equal("domicilio.codigoPostal", Assert.Single(Validar("k", Valida(Dom(cp)))).Campo);

    [Fact]
    public void ElDomicilioRespetaLosLargosDeLaBase() =>
        Assert.Equal(["domicilio.destinatario", "domicilio.telefono", "domicilio.calle", "domicilio.ciudad", "domicilio.estado"],
            Validar("k", Valida(new(new string('a', 121), new string('1', 21), new string('c', 201), new string('d', 101), new string('e', 61), "06600"))).Select(e => e.Campo));

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void SinMetodoDeEnvioEsInvalido(string? metodo) => Assert.Equal("metodoEnvioId", Assert.Single(Validar("k", Valida(metodo: metodo))).Campo);

    // --- Catálogo, envío y tipo de cambio (todo 400/503 antes de guardar) ---
    private async Task<ErrorUniforme> Rechazo(CrearPedidoComando cmd)
    {
        var error = Falla(await Crear().Handle(cmd, default));
        Assert.Empty(_pedidos.Pedidos);
        Assert.Empty(_pedidos.Mensajes);
        return error;
    }

    [Fact]
    public async Task UnDisenoInexistenteONoPublicadoEsInvalido()
    {
        var (d, v) = Par("calavera");
        var e1 = await Rechazo(Pedir("k", "STANDARD", Dom(), L("nada", v.Id, 1)));
        _catalogo.Despublicar(d);
        var e2 = await Rechazo(Pedir("k", "STANDARD", Dom(), L(d.Slug, v.Id, 1)));

        Assert.Equal((TipoError.Validacion, TipoError.Validacion), (e1.Tipo, e2.Tipo));
        Assert.Contains("lineas[0].disenoSlug", e1.Campos!.Keys);
        Assert.Contains("lineas[0].disenoSlug", e2.Campos!.Keys);
    }

    [Fact]
    public async Task UnaVarianteInexistenteInactivaOAjenaAlDisenoEsInvalida()
    {
        var (d, v) = Par("calavera");
        var otra = Par("lobo");
        var inactiva = _catalogo.AgregarVariante("Black", "XL");
        _catalogo.Relacionar(d, inactiva);
        _catalogo.Desactivar(inactiva);

        foreach (var variante in new[] { Guid.NewGuid(), inactiva.Id, otra.V.Id })
            Assert.Contains("lineas[0].varianteId", (await Rechazo(Pedir("k", "STANDARD", Dom(), L(d.Slug, variante, 1)))).Campos!.Keys);
        Assert.NotEqual(Guid.Empty, v.Id);
    }

    [Fact]
    public async Task LaMismaParejaRepetidaSumaYNoPuedePasarDelMaximo()
    {
        var (d, v) = Par("calavera");

        var e = await Rechazo(Pedir("k", "STANDARD", Dom(), L(d.Slug, v.Id, 6), L(d.Slug, v.Id, 6)));

        Assert.Contains("lineas", e.Campos!.Keys);
    }

    [Fact]
    public async Task UnMetodoDeEnvioQueYaNoSeOfreceEsInvalidoYNoCobraNada()
    {
        var (d, v) = Par("calavera");

        var e = await Rechazo(Pedir("k", "EXPRESS", Dom(), L(d.Slug, v.Id, 1)));

        Assert.Contains("metodoEnvioId", e.Campos!.Keys);
    }

    [Fact]
    public async Task SinTipoDeCambioNoSeCreaNada()
    {
        var (d, v) = Par("calavera");
        _precios.HayTipoCambio = false;

        var e = await Rechazo(Pedir("k", "STANDARD", Dom(), L(d.Slug, v.Id, 1)));

        Assert.Equal(TipoError.NoDisponible, e.Tipo);
    }

    [Fact]
    public async Task SiPrintfulFallaLaExcepcionSubeSinCrearNada()
    {
        var (d, v) = Par("calavera");
        _proveedor.Falla = new InvalidOperationException("boom");

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await Crear().Handle(Pedir("k", "STANDARD", Dom(), L(d.Slug, v.Id, 1)), default));

        Assert.Empty(_pedidos.Pedidos);
    }

    // --- Leer ---
    [Fact]
    public async Task LaDuenaVeSuPedidoYOtraUsuariaRecibeNoEncontrado()
    {
        var dto = await Creado();

        var propio = await Obtener().Handle(new ObtenerPedidoQuery(Usuaria, dto.Id), default);
        var ajeno = await Obtener().Handle(new ObtenerPedidoQuery(Guid.NewGuid(), dto.Id), default);
        var inexistente = await Obtener().Handle(new ObtenerPedidoQuery(Usuaria, Guid.NewGuid()), default);

        Igual(dto, propio.Valor!);
        Assert.Equal(TipoError.NoEncontrado, Falla(ajeno).Tipo);
        Assert.Equal(TipoError.NoEncontrado, Falla(inexistente).Tipo);
    }

    // --- Pagar (T010, T012) ---
    [Fact]
    public async Task MarcarPagadoCongelaYEscribePedidoPagadoUnaSolaVez()
    {
        var dto = await Creado();

        var primero = await Pagar().Handle(new MarcarPedidoPagadoComando(dto.Id, 57900), default);
        var segundo = await Pagar().Handle(new MarcarPedidoPagadoComando(dto.Id, 57900), default);

        Assert.Equal((ResultadoPago.Marcado, ResultadoPago.YaEstabaPagado), (primero.Valor!.Resultado, segundo.Valor!.Resultado));
        Assert.Equal("Pagado", primero.Valor.Pedido.Estado);
        Igual(primero.Valor.Pedido, segundo.Valor.Pedido);
        Assert.Equal(["pedido.creado", "pedido.pagado"], _pedidos.Mensajes.Select(m => m.Tipo));
        Assert.NotNull(_pedidos.Pedidos[0].PagadoUtc);
    }

    [Fact]
    public async Task MarcarPagadoReintentaSiOtraPeticionCambioElPedidoAntes()
    {
        var dto = await Creado();
        _pedidos.ConflictosPendientes = 1;

        var r = await Pagar().Handle(new MarcarPedidoPagadoComando(dto.Id, 57900), default);

        Assert.Equal("Pagado", r.Valor!.Pedido.Estado);
        Assert.Single(_pedidos.Mensajes, m => m.Tipo == "pedido.pagado");
    }

    [Fact]
    public async Task MarcarPagadoUnPedidoInexistenteEsNoEncontrado() =>
        Assert.Equal(TipoError.NoEncontrado, Falla(await Pagar().Handle(new MarcarPedidoPagadoComando(Guid.NewGuid(), 57900), default)).Tipo);

    [Fact]
    public async Task UnPedidoCanceladoNoSePuedePagar()
    {
        var dto = await Creado();
        _pedidos.Pedidos[0].Cancelar(DateTimeOffset.UnixEpoch);

        var r = await Pagar().Handle(new MarcarPedidoPagadoComando(dto.Id, 57900), default);

        Assert.Equal(ResultadoPago.NoPagable, r.Valor!.Resultado);
        Assert.DoesNotContain(_pedidos.Mensajes, m => m.Tipo == "pedido.pagado");
    }

    // --- Recalcular (RF-008) ---
    [Fact]
    public async Task RecalcularRefrescaPreciosYEnvioDeUnPedidoPendiente()
    {
        var dto = await Creado();
        _precios.TipoCambio = 25m;
        _cache.Entradas.Clear();

        var r = await Recalcular().Handle(new RecalcularPedidoPendienteComando(dto.Id), default);

        Assert.Equal(224m, r.Valor!.EnvioMxn); // 8.95 × 25 = 223.75 → 224
        Assert.Equal(400m, r.Valor.SubtotalMxn); // el motor falso no depende del tipo de cambio: 10 × 20 × 2
        Assert.Equal(624m, r.Valor.TotalMxn);
        Assert.Equal("PendientePago", r.Valor.Estado);
    }

    [Fact]
    public async Task RecalcularUnPedidoPagadoEsConflictoYNoCambiaNada()
    {
        var dto = await Creado();
        await Pagar().Handle(new MarcarPedidoPagadoComando(dto.Id, 57900), default);
        _precios.TipoCambio = 25m;
        _cache.Entradas.Clear();

        var e = Falla(await Recalcular().Handle(new RecalcularPedidoPendienteComando(dto.Id), default));

        Assert.Equal(TipoError.Conflicto, e.Tipo);
        Assert.Equal(179m, _pedidos.Pedidos[0].EnvioMxn);
    }

    [Fact]
    public async Task RecalcularSinTipoDeCambioOConUnMetodoQueDesaparecioNoTocaElPedido()
    {
        var dto = await Creado();
        _precios.HayTipoCambio = false;
        Assert.Equal(TipoError.NoDisponible, Falla(await Recalcular().Handle(new RecalcularPedidoPendienteComando(dto.Id), default)).Tipo);

        _precios.HayTipoCambio = true;
        _proveedor.Tarifas.Clear();
        _cache.Entradas.Clear();
        Assert.Equal(TipoError.Validacion, Falla(await Recalcular().Handle(new RecalcularPedidoPendienteComando(dto.Id), default)).Tipo);
        Assert.Equal(579m, _pedidos.Pedidos[0].TotalMxn);
    }
}
