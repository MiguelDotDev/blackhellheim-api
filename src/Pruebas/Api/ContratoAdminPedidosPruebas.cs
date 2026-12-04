using System.Text.Json.Nodes;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Contratos;
using Xunit;

namespace BlackHellHeim.Pruebas.Api;

/// <summary>HU-38: contrato implementado, con sesión y 401/403 en cada operación. La comparación con lo publicado compone todos los contratos (ContratoPedidosPruebas).</summary>
public class ContratoAdminPedidosPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private static JsonObject Leer() => LectorContratos.ConvertirYaml(File.ReadAllText(Path.Combine(
        LectorContratos.BuscarRaiz(AppContext.BaseDirectory), "specs", "038-admin-pedidos", "contratos", "openapi.yaml")));

    [Fact]
    public void LasCuatroOperacionesExigenSesionYDeclaran401Y403()
    {
        var operaciones = ((JsonObject)Leer()["paths"]!).SelectMany(p => ((JsonObject)p.Value!).Select(m => (JsonObject)m.Value!)).ToList();

        Assert.Equal(4, operaciones.Count);
        Assert.All(operaciones, o =>
        {
            Assert.NotNull(o["security"]?.AsArray().FirstOrDefault(x => x!["bearer"] is not null));
            Assert.NotNull(o["responses"]!["401"]);
            Assert.NotNull(o["responses"]!["403"]);
        });
    }

    [Fact]
    public async Task ElEstadoSePublicaComoEnumEnElFiltroYEnLosPedidos()
    {
        var publicado = JsonNode.Parse(await fabrica.CreateClient().GetStringAsync("/openapi/v1.json"))!;
        var filtro = publicado["paths"]!["/admin/pedidos"]!["get"]!["parameters"]!.AsArray().Single(p => p!["name"]!.GetValue<string>() == "estado")!;

        Assert.Equal(7, filtro["schema"]!["enum"]?.AsArray().Count);
        foreach (var nombre in new[] { "PedidoAdminDto", "PedidoAdminResumenDto" })
            Assert.Equal(7, publicado["components"]!["schemas"]![nombre]!["properties"]!["estado"]!["enum"]?.AsArray().Count);
    }

    [Fact]
    public void ElContratoYaNoEstaMarcadoComoPendiente() => Assert.Null(Leer()["x-pendiente"]);
}
