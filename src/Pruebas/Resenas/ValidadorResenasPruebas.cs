using BlackHellHeim.Aplicacion.Resenas;
using Xunit;

namespace BlackHellHeim.Pruebas.Resenas;

public class ValidadorResenasPruebas
{
    private static string[] Campos(int? estrellas, string? comentario = null, string? alias = null) =>
        new ValidadorGuardarResena().Validar(new GuardarResenaComando(Guid.NewGuid(), "lobo", new ResenaSolicitud { Estrellas = estrellas, Comentario = comentario, Alias = alias }))
            .Select(e => e.Campo).ToArray();

    [Fact]
    public void AceptaLosLimites()
    {
        Assert.Empty(Campos(1));
        Assert.Empty(Campos(5, " " + new string('x', 1000) + " ", " " + new string('a', 40) + " "));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(6)]
    public void RechazaEstrellasFueraDeRango(int? estrellas) => Assert.Equal(["estrellas"], Campos(estrellas));

    [Fact]
    public void RechazaTextosLargosYAliasConArroba()
    {
        Assert.Equal(["comentario", "alias"], Campos(3, new string('x', 1001), new string('a', 41)));
        Assert.Equal(["alias"], Campos(3, alias: "ana@correo.test"));
    }
}
