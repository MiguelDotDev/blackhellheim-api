using BlackHellHeim.Dominio.Carritos;
using BlackHellHeim.Dominio.Disenos;
using Xunit;

namespace BlackHellHeim.Pruebas.Carritos;

/// <summary>T007 (dominio): reglas del carrito; la identidad de la línea es la pareja diseño + variante.</summary>
public class DominioCarritoPruebas
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly LimitesCarrito Limites = new(MaxLineas: 20, MaxCantidad: 10);

    private static Carrito Nuevo() => Carrito.Crear(Guid.NewGuid(), Ahora);

    [Fact]
    public void FijarCreaLaLineaYUnaSegundaVezLaActualiza()
    {
        var c = Nuevo();
        var diseno = Guid.NewGuid();
        var variante = Guid.NewGuid();

        c.Fijar(diseno, variante, 2, Limites, Ahora);
        c.Fijar(diseno, variante, 5, Limites, Ahora);

        var linea = Assert.Single(c.Lineas);
        Assert.Equal((diseno, variante, 5), (linea.DisenoId, linea.VarianteId, (int)linea.Cantidad));
    }

    [Fact]
    public void CantidadCeroEliminaLaLineaYSiNoExistiaNoHaceNada()
    {
        var c = Nuevo();
        var diseno = Guid.NewGuid();
        var variante = Guid.NewGuid();
        c.Fijar(diseno, variante, 3, Limites, Ahora);

        c.Fijar(diseno, variante, 0, Limites, Ahora);
        c.Fijar(Guid.NewGuid(), Guid.NewGuid(), 0, Limites, Ahora);

        Assert.Empty(c.Lineas);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void UnaCantidadFueraDeRangoSeRechaza(int cantidad)
    {
        var c = Nuevo();

        var e = Assert.Throws<ReglaDeNegocioException>(() => c.Fijar(Guid.NewGuid(), Guid.NewGuid(), cantidad, Limites, Ahora));

        Assert.Equal("cantidad_invalida", e.Codigo);
        Assert.Empty(c.Lineas);
    }

    [Fact]
    public void ElMismoVarianteIdEnDosDisenosSonDosLineas()
    {
        var c = Nuevo();
        var variante = Guid.NewGuid();

        c.Fijar(Guid.NewGuid(), variante, 1, Limites, Ahora);
        c.Fijar(Guid.NewGuid(), variante, 1, Limites, Ahora);

        Assert.Equal(2, c.Lineas.Count);
    }

    [Fact]
    public void LaLineaVeintiunaSeRechazaPeroActualizarUnaExistenteSigueSiendoPosible()
    {
        var c = Nuevo();
        var primera = (Diseno: Guid.NewGuid(), Variante: Guid.NewGuid());
        c.Fijar(primera.Diseno, primera.Variante, 1, Limites, Ahora);
        for (var i = 1; i < 20; i++) c.Fijar(Guid.NewGuid(), Guid.NewGuid(), 1, Limites, Ahora);

        var e = Assert.Throws<ReglaDeNegocioException>(() => c.Fijar(Guid.NewGuid(), Guid.NewGuid(), 1, Limites, Ahora));
        c.Fijar(primera.Diseno, primera.Variante, 4, Limites, Ahora);

        Assert.Equal("limite_lineas", e.Codigo);
        Assert.Equal(20, c.Lineas.Count);
    }

    [Fact]
    public void SumarAcumulaLasCantidadesConTopeDeDiez()
    {
        var c = Nuevo();
        var diseno = Guid.NewGuid();
        var variante = Guid.NewGuid();
        c.Fijar(diseno, variante, 7, Limites, Ahora);

        var resultado = c.Sumar(diseno, variante, 6, Limites, Ahora);

        Assert.Equal(10, resultado);
        Assert.Equal(10, c.Lineas.Single().Cantidad);
    }

    [Fact]
    public void SumarCreaLaLineaNuevaYRespetaElLimiteDeLineas()
    {
        var c = Nuevo();
        for (var i = 0; i < 20; i++) c.Sumar(Guid.NewGuid(), Guid.NewGuid(), 1, Limites, Ahora);

        var e = Assert.Throws<ReglaDeNegocioException>(() => c.Sumar(Guid.NewGuid(), Guid.NewGuid(), 1, Limites, Ahora));

        Assert.Equal("limite_lineas", e.Codigo);
    }

    [Fact]
    public void VaciarQuitaTodasLasLineas()
    {
        var c = Nuevo();
        c.Fijar(Guid.NewGuid(), Guid.NewGuid(), 1, Limites, Ahora);

        c.Vaciar(Ahora);

        Assert.Empty(c.Lineas);
    }
}
