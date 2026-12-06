using BlackHellHeim.Aplicacion.Comun.Validacion;
using BlackHellHeim.Aplicacion.Envios;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Aplicacion.Webhooks;
using BlackHellHeim.Infraestructura.Pedidos;

namespace BlackHellHeim.Api.Comun;

public static class RegistroPedidos
{
    /// <summary>Pedidos (HU-28): repositorio, validador y el manejador de cotización que recotiza el envío al crear.</summary>
    public static IServiceCollection AgregarPedidos(this IServiceCollection servicios)
    {
        servicios.AddScoped<IRepositorioPedidos, RepositorioPedidos>();
        servicios.AddScoped<IValidadorSolicitud<CrearPedidoComando>, ValidadorCrearPedido>();
        servicios.AddScoped<IValidadorSolicitud<ListarPedidosQuery>, ValidadorListarPedidos>();
        servicios.AddScoped<IValidadorSolicitud<ListarPedidosAdminQuery>, ValidadorListarPedidosAdmin>();
        servicios.AddScoped<ManejadorCotizarEnvio>();
        servicios.AddScoped<IManejadorEventoProveedor, ManejadorEnvioPrintful>(); // HU-32
        return servicios;
    }
}
