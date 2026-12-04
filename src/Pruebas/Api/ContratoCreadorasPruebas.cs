using System.Text.Json.Nodes;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Contratos;
using Xunit;

namespace BlackHellHeim.Pruebas.Api;

/// <summary>HU-31: el contrato ya está implementado y sus operaciones exigen sesión. La comparación con lo publicado compone todos los contratos (ContratoPedidosPruebas).</summary>
public class ContratoCreadorasPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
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
    public async Task El429DeValidarDeclaraRetryAfterEnElContratoYEnLoPublicado()
    {
        var publicado = (JsonObject)JsonNode.Parse(await fabrica.CreateClient().GetStringAsync("/openapi/v1.json"))!;

        foreach (var documento in new[] { Leer(), publicado })
        {
            var referencia = documento["paths"]!["/codigos-creadora/validar"]!["post"]!["responses"]!["429"]!["content"]!["application/problem+json"]!["schema"]!["$ref"]!.GetValue<string>();
            var esquema = documento["components"]!["schemas"]![referencia.Split('/')[^1]]!;
            Assert.Equal("integer", esquema["properties"]!["retryAfter"]?["type"]?.ToString());
            Assert.Contains("retryAfter", esquema["required"]!.AsArray().Select(v => v!.GetValue<string>()));
        }
    }

    [Fact]
    public void ElContratoYaNoEstaMarcadoComoPendiente() => Assert.Null(Leer()["x-pendiente"]);
}
