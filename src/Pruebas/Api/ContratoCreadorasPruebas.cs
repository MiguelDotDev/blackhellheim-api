using System.Text.Json.Nodes;
using BlackHellHeim.Pruebas.Contratos;
using Xunit;

namespace BlackHellHeim.Pruebas.Api;

/// <summary>HU-31: el contrato ya está implementado y sus operaciones exigen sesión. La comparación con lo publicado compone todos los contratos (ContratoPedidosPruebas).</summary>
public class ContratoCreadorasPruebas
{
    private static JsonObject Leer() => LectorContratos.ConvertirYaml(File.ReadAllText(Path.Combine(
        LectorContratos.BuscarRaiz(AppContext.BaseDirectory), "specs", "031-codigo-creadora", "contratos", "openapi.yaml")));

    [Fact]
    public void LasTresOperacionesExigenSesionBearer()
    {
        var operaciones = ((JsonObject)Leer()["paths"]!).SelectMany(p => ((JsonObject)p.Value!).Select(m => (JsonObject)m.Value!)).ToList();

        Assert.Equal(3, operaciones.Count);
        Assert.All(operaciones, o => Assert.NotNull(o["security"]?.AsArray().FirstOrDefault(x => x!["bearer"] is not null)));
    }

    [Fact]
    public void ElContratoYaNoEstaMarcadoComoPendiente() => Assert.Null(Leer()["x-pendiente"]);
}
