using System.Text.Json.Nodes;
using BlackHellHeim.Pruebas.Comun;
using BlackHellHeim.Pruebas.Contratos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Api;

/// <summary>T001: el contrato de la 029 coincide con lo publicado; el pago exige sesión y el webhook no.</summary>
public class ContratoPagosPruebas(FabricaApiPruebas fabrica) : IClassFixture<FabricaApiPruebas>
{
    private const string Carpeta = "029-pago-stripe";

    private static JsonObject LeerContrato() => LectorContratos.ConvertirYaml(File.ReadAllText(Path.Combine(
        LectorContratos.BuscarRaiz(AppContext.BaseDirectory), "specs", Carpeta, "contratos", "openapi.yaml")));

    private async Task<JsonObject> Publicado() => (JsonObject)JsonNode.Parse(await fabrica.CreateClient().GetStringAsync("/openapi/v1.json"))!;

    [Fact]
    public async Task ElContratoDePagosCoincideConElDocumentoPublicadoEnAmbosSentidos()
    {
        var contratos = LectorContratos.LeerTodos(LectorContratos.BuscarRaiz(AppContext.BaseDirectory)).ToDictionary(c => c.Key, c => c.Value);
        contratos[Carpeta] = LeerContrato();

        var composicion = ComparadorContratos.Componer(contratos);
        var diferencias = composicion.Errores.ToList();
        diferencias.AddRange(ComparadorContratos.Comparar(ComparadorContratos.Proyectar(composicion), ComparadorContratos.Proyectar(await Publicado())));

        Assert.True(diferencias.Count == 0, "El documento publicado no coincide con el contrato 029:\n" + string.Join("\n", diferencias));
    }

    [Fact]
    public void SoloElPagoExigeSesion()
    {
        var rutas = fabrica.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var pago = rutas.Single(e => e.RoutePattern.RawText == "/pedidos/{id:guid}/pago");
        var webhook = rutas.Single(e => e.RoutePattern.RawText == "/webhooks/stripe");

        Assert.NotNull(pago.Metadata.GetMetadata<IAuthorizeData>());
        Assert.Null(pago.Metadata.GetMetadata<IAllowAnonymous>());
        Assert.NotNull(webhook.Metadata.GetMetadata<IAllowAnonymous>());
    }

    [Fact]
    public void ElContratoYaNoEstaMarcadoComoPendiente() => Assert.Null(LeerContrato()["x-pendiente"]);
}
