using System.Text.Json.Nodes;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Contratos;
using Xunit;

namespace BlackHellHeim.Pruebas.Api;

/// <summary>T001: el contrato de la 028 coincide con lo publicado y exige sesión en sus operaciones.</summary>
public class ContratoPedidosPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private const string Carpeta = "028-pedidos";

    private static JsonObject LeerContrato() => LectorContratos.ConvertirYaml(File.ReadAllText(Path.Combine(
        LectorContratos.BuscarRaiz(AppContext.BaseDirectory), "specs", Carpeta, "contratos", "openapi.yaml")));

    [Fact]
    public async Task ElContratoDePedidosCoincideConElDocumentoPublicadoEnAmbosSentidos()
    {
        var contratos = LectorContratos.LeerTodos(LectorContratos.BuscarRaiz(AppContext.BaseDirectory)).ToDictionary(c => c.Key, c => c.Value);
        contratos[Carpeta] = LeerContrato();
        var publicado = (JsonObject)JsonNode.Parse(await fabrica.CreateClient().GetStringAsync("/openapi/v1.json"))!;

        var composicion = ComparadorContratos.Componer(contratos);
        var diferencias = composicion.Errores.ToList();
        diferencias.AddRange(ComparadorContratos.Comparar(ComparadorContratos.Proyectar(composicion), ComparadorContratos.Proyectar(publicado)));

        Assert.True(diferencias.Count == 0, "El documento publicado no coincide con el contrato 028:\n" + string.Join("\n", diferencias));
    }

    [Fact]
    public void LasOperacionesDelContratoExigenSesionBearer()
    {
        var paths = (JsonObject)LeerContrato()["paths"]!;
        var operaciones = paths.SelectMany(p => ((JsonObject)p.Value!).Select(m => (Ruta: p.Key, Metodo: m.Key, Operacion: (JsonObject)m.Value!))).ToList();

        Assert.Equal(2, operaciones.Count);
        Assert.All(operaciones, o => Assert.NotNull(o.Operacion["security"]?.AsArray().FirstOrDefault(x => x!["bearer"] is not null)));
    }

    [Fact]
    public void ElContratoYaNoEstaMarcadoComoPendiente() => Assert.Null(LeerContrato()["x-pendiente"]);
}
