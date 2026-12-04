using BlackHellHeim.Aplicacion.Comun.Errores;
using BlackHellHeim.Aplicacion.Creadoras;
using BlackHellHeim.Dominio.Creadoras;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Pruebas.Dobles;
using Xunit;

namespace BlackHellHeim.Pruebas.Creadoras;

/// <summary>HU-31: formato, normalización y casos de uso de los códigos de creadora.</summary>
public class CodigosCreadoraPruebas
{
    private readonly RepositorioCodigosEnMemoria _codigos = new();
    private readonly ContextoEjecucionFalso _contexto = new() { IdCorrelacion = "corr" };

    [Theory]
    [InlineData("ANA1", "ANA1")]
    [InlineData("  ana10 \n", "ANA10")]
    [InlineData("abcdefghij0123456789", "ABCDEFGHIJ0123456789")]
    public void NormalizaRecortandoYEnMayusculas(string texto, string esperado) => Assert.Equal(esperado, CodigoCreadora.Normalizar(texto));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ANA")]
    [InlineData("abcdefghij0123456789X")]
    [InlineData("ANA 10")]
    [InlineData("ANA-10")]
    [InlineData("ANA_10")]
    [InlineData("AÑA10")]
    [InlineData("ANAſ")] // la s larga se volvería S al pasar a mayúsculas
    [InlineData("ANA\n10")]
    [InlineData("ANA١٠")]
    public void RechazaFormatosInvalidos(string? texto) => Assert.Null(CodigoCreadora.Normalizar(texto));

    [Fact]
    public void UnCodigoNaceActivoYNormalizado()
    {
        var c = CodigoCreadora.Crear(" ana10 ", "  Ana  ", DateTimeOffset.UnixEpoch);

        Assert.Equal(("ANA10", "Ana", true, DateTimeOffset.UnixEpoch), (c.Codigo, c.NombreCreadora, c.Activo, c.CreadoUtc));
    }

    [Theory]
    [InlineData("no", "Ana")]
    [InlineData("ANA10", " ")]
    public void ElDominioNoCreaCodigosInvalidos(string codigo, string nombre) =>
        Assert.Throws<ReglaDeNegocioException>(() => CodigoCreadora.Crear(codigo, nombre, DateTimeOffset.UnixEpoch));

    private ManejadorCrearCodigoCreadora Crear() => new(_codigos, TimeProvider.System, _contexto);

    private static CrearCodigoCreadoraComando Alta(string? codigo, string? nombre = "Ana") => new(new(codigo, nombre));

    [Fact]
    public async Task CreaYUnDuplicadoSinDistinguirMayusculasEsConflictoEnElCampo()
    {
        var primero = await Crear().Handle(Alta("ana10"), default);
        var segundo = await Crear().Handle(Alta(" ANA10 "), default);

        Assert.Equal("ANA10", primero.Valor!.Codigo);
        Assert.Equal((TipoError.Conflicto, "codigo_creadora_duplicado"), (segundo.Error!.Tipo, segundo.Error.Codigo));
        Assert.True(segundo.Error.Campos!.ContainsKey("codigo"));
        Assert.Single(_codigos.Codigos);
    }

    [Theory]
    [InlineData(null, "Ana", "codigo")]
    [InlineData("a b c", "Ana", "codigo")]
    [InlineData("ANA10", null, "nombreCreadora")]
    [InlineData("ANA10", "  ", "nombreCreadora")]
    public void ElAltaValidaCadaCampo(string? codigo, string? nombre, string campo) =>
        Assert.Equal(campo, Assert.Single(new ValidadorCrearCodigoCreadora().Validar(Alta(codigo, nombre))).Campo);

    [Fact]
    public void ElNombreAdmiteHasta120Caracteres()
    {
        Assert.Empty(new ValidadorCrearCodigoCreadora().Validar(Alta("ANA10", " " + new string('a', 120) + " ")));
        Assert.Single(new ValidadorCrearCodigoCreadora().Validar(Alta("ANA10", new string('a', 121))));
    }

    [Theory]
    [InlineData(0, 10, "pagina")]
    [InlineData(1, 0, "tamano")]
    [InlineData(1, 51, "tamano")]
    public void LaListaValidaLaPaginacion(int pagina, int tamano, string campo) =>
        Assert.Equal(campo, Assert.Single(new ValidadorListarCodigosCreadora().Validar(new(pagina, tamano))).Campo);

    [Fact]
    public async Task ListaPaginadaDelMasRecienteAlMasAntiguo()
    {
        _codigos.Agregar("VIEJO", creado: DateTimeOffset.UnixEpoch);
        _codigos.Agregar("NUEVO", creado: DateTimeOffset.UnixEpoch.AddDays(1));

        var r = await new ManejadorListarCodigosCreadora(_codigos).Handle(new(null, null), default);

        Assert.Equal((1, 10, 2), (r.Valor!.Pagina, r.Valor.Tamano, r.Valor.Total));
        Assert.Equal(["NUEVO", "VIEJO"], r.Valor.Elementos.Select(c => c.Codigo));
    }

    [Fact]
    public async Task ValidarDevuelveElCodigoNormalizadoEInexistenteEInactivoDanElMismoError()
    {
        _codigos.Agregar("ANA10");
        _codigos.Agregar("BAJA1");
        _codigos.Inactivos.Add("BAJA1");
        var manejador = new ManejadorValidarCodigoCreadora(_codigos, _contexto);

        Assert.Equal("ANA10", (await manejador.Handle(new(" ana10 "), default)).Valor!.Codigo);
        var inexistente = (await manejador.Handle(new("NADA1"), default)).Error!;
        var inactivo = (await manejador.Handle(new("BAJA1"), default)).Error!;

        Assert.Equal((TipoError.Validacion, inexistente.Codigo, inexistente.Mensaje), (inactivo.Tipo, inactivo.Codigo, inactivo.Mensaje));
        Assert.Equal(["Ese código no está disponible."], inexistente.Campos!["codigo"]);
        Assert.Equal(inexistente.Campos["codigo"], inactivo.Campos!["codigo"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no")]
    public void ValidarExigeUnCodigoConFormato(string? codigo) =>
        Assert.Equal("codigo", Assert.Single(new ValidadorValidarCodigoCreadora().Validar(new(codigo))).Campo);
}
