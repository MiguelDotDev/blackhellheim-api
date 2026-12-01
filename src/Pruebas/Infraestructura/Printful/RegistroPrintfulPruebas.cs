using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Impresion;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlackHellHeim.Pruebas.Infraestructura.Printful;

public class RegistroPrintfulPruebas
{
    /// <summary>La descarga de imágenes solo valida la URL inicial: el cliente no debe seguir redirecciones.</summary>
    [Fact]
    public void ElClienteDePrintfulNoSigueRedirecciones()
    {
        using var servicios = new ServiceCollection()
            .AddSingleton(TimeProvider.System)
            .AgregarPrintful(new ConfigurationBuilder().Build())
            .BuildServiceProvider();

        var manejador = servicios.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(nameof(IProveedorImpresion));
        while (manejador is DelegatingHandler delegado) manejador = delegado.InnerHandler!;

        Assert.False(Assert.IsType<SocketsHttpHandler>(manejador).AllowAutoRedirect);
    }
}
