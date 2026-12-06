using System.Text.Json;
using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Comun.Errores;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Api;

public class TraductorProblemasTitulosPruebas
{
    [Theory]
    [InlineData("base_no_disponible", "Base de datos no disponible")]
    [InlineData("webhook_no_configurado", "Webhook no disponible")]
    [InlineData("pago_no_configurado", "Pago no disponible")]
    [InlineData("otro_servicio", "Servicio no disponible")]
    public async Task ElTituloDel503PorNoDisponibleDependeDelCodigo(string codigo, string titulo)
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        http.Response.Body = new MemoryStream();

        await TraductorProblemas.Traducir(new ErrorUniforme(TipoError.NoDisponible, codigo, "m", null, "c1"), "/x").ExecuteAsync(http);

        http.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(http.Response.Body);
        Assert.Equal(503, http.Response.StatusCode);
        Assert.Equal(titulo, json.RootElement.GetProperty("title").GetString());
    }
}
