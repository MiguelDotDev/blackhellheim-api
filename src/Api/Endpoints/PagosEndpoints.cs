using System.Security.Claims;
using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Pagos;
using Mediator;

namespace BlackHellHeim.Api.Endpoints;

/// <summary>Pago de un pedido (<c>specs/029-pago-stripe/contratos/openapi.yaml</c>): exige sesión; el monto sale del pedido.</summary>
public static class PagosEndpoints
{
    public static IEndpointRouteBuilder MapearPagos(this IEndpointRouteBuilder rutas)
    {
        var pagar = rutas.MapPost("/pedidos/{id:guid}/pago", async (Guid id, ISender e, HttpContext h, CancellationToken c) =>
            {
                var r = await e.Send(new IniciarPagoComando(Guid.Parse(h.User.FindFirstValue("sub")!), id), c);
                return r.EsExito ? Results.Json(r.Valor, statusCode: StatusCodes.Status200OK) : TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");
            })
            .RequireAuthorization().WithName("iniciarPago").Produces<SesionPagoDto>();
        foreach (var estado in new[] { 400, 401, 404, 409, 502, 503, 504, 500 }) pagar.ProducesProblem(estado);
        return rutas;
    }
}
