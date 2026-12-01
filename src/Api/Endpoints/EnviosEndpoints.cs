using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Envios;
using Mediator;

namespace BlackHellHeim.Api.Endpoints;

/// <summary>Cotización de envío (<c>specs/026-cotizar-envio/contratos/openapi.yaml</c>): exige sesión y el costo lo calcula siempre el servidor.</summary>
public static class EnviosEndpoints
{
    public static IEndpointRouteBuilder MapearEnvios(this IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/envios").RequireAuthorization();

        var cotizar = grupo.MapPost("/cotizar", async (CotizarEnvioSolicitud cuerpo, ISender e, HttpContext h, CancellationToken c) =>
            {
                var r = await e.Send(new CotizarEnvioComando(cuerpo), c);
                return r.EsExito ? Results.Json(r.Valor, statusCode: StatusCodes.Status200OK) : TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");
            })
            .WithName("cotizarEnvio").Produces<IReadOnlyList<MetodoEnvioDto>>();
        foreach (var estado in new[] { 400, 401, 502, 503, 504, 500 }) cotizar.ProducesProblem(estado);

        return rutas;
    }
}
