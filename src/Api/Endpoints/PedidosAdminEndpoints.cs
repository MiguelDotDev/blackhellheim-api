using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Autenticacion;
using BlackHellHeim.Dominio.Pedidos;
using Mediator;
using Microsoft.OpenApi;

namespace BlackHellHeim.Api.Endpoints;

/// <summary>Administración de pedidos y ventas (<c>specs/038-admin-pedidos</c>): todo exige rol Administrador.</summary>
public static class PedidosAdminEndpoints
{
    public static IEndpointRouteBuilder MapearPedidosAdmin(this IEndpointRouteBuilder rutas)
    {
        var admin = rutas.MapGroup("/admin").RequireAuthorization(p => p.RequireRole(Roles.Administrador));

        admin.MapGet("/pedidos", async (int? pagina, int? tamano, string? estado, string? codigo, bool? soloCompras, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ListarPedidosAdminQuery(pagina, tamano, estado, codigo, soloCompras), c), h))
            .WithName("listarPedidosAdmin").Produces<PaginaPedidosAdminDto>().Errores(400, 401, 403)
            .AddOpenApiOperationTransformer((operacion, _, _) =>
            {
                // El parámetro se lee como texto para responder 400 uniforme; el contrato declara su enum.
                foreach (var parametro in operacion.Parameters ?? [])
                    if (parametro is OpenApiParameter { Name: "estado", Schema: OpenApiSchema esquema })
                        esquema.Enum = [.. Enum.GetNames<EstadoPedido>().Select(n => (System.Text.Json.Nodes.JsonNode)n)];
                return Task.CompletedTask;
            });

        admin.MapGet("/pedidos/{id:guid}", async (Guid id, ISender e, HttpContext h, CancellationToken c) =>
                SinAlmacenar(await e.Send(new ObtenerPedidoAdminQuery(id), c), h))
            .WithName("obtenerPedidoAdmin").Produces<PedidoAdminDto>().Errores(401, 403, 404);

        admin.MapPost("/pedidos/{id:guid}/entregar", async (Guid id, ISender e, HttpContext h, CancellationToken c) =>
                SinAlmacenar(await e.Send(new EntregarPedidoComando(id), c), h))
            .WithName("entregarPedido").Produces<PedidoAdminDto>().Errores(401, 403, 404, 409);

        admin.MapGet("/ventas", async (ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ObtenerVentasQuery(), c), h))
            .WithName("obtenerVentas").Produces<VentasDto>().Errores(401, 403);

        return rutas;
    }

    // Respuestas con domicilio: ningún intermediario ni el navegador debe guardarlas.
    private static IResult SinAlmacenar(ResultadoCasoDeUso<PedidoAdminDto> r, HttpContext h)
    {
        h.Response.Headers.CacheControl = "no-store";
        return Responder(r, h);
    }

    private static IResult Responder<T>(ResultadoCasoDeUso<T> r, HttpContext h) =>
        r.EsExito ? Results.Json(r.Valor, statusCode: StatusCodes.Status200OK) : TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");

    private static RouteHandlerBuilder Errores(this RouteHandlerBuilder b, params int[] estados)
    {
        foreach (var estado in estados.Append(500)) b.ProducesProblem(estado);
        return b;
    }
}
