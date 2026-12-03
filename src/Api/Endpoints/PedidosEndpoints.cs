using System.Security.Claims;
using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Pedidos;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace BlackHellHeim.Api.Endpoints;

/// <summary>Pedidos (<c>specs/028-pedidos</c> y <c>specs/034-historial-pedidos</c>): exigen sesión; los montos los calcula siempre el servidor y cada usuaria solo ve los suyos.</summary>
public static class PedidosEndpoints
{
    public static IEndpointRouteBuilder MapearPedidos(this IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/pedidos").RequireAuthorization();

        var crear = grupo.MapPost("", async (CrearPedidoSolicitud cuerpo, [FromHeader(Name = "Idempotency-Key")] string? clave, ISender e, HttpContext h, CancellationToken c) =>
            {
                var r = await e.Send(new CrearPedidoComando(Usuario(h), clave, cuerpo), c);
                if (!r.EsExito) return TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");
                return Results.Json(r.Valor!.Pedido, statusCode: r.Valor.Creado ? StatusCodes.Status201Created : StatusCodes.Status200OK);
            })
            .WithName("crearPedido").Produces<PedidoDto>(StatusCodes.Status201Created).Produces<PedidoDto>();
        foreach (var estado in new[] { 400, 401, 409, 502, 503, 504, 500 }) crear.ProducesProblem(estado);

        var listar = grupo.MapGet("", async (int? pagina, int? tamano, ISender e, HttpContext h, CancellationToken c) =>
            {
                var r = await e.Send(new ListarPedidosQuery(Usuario(h), pagina, tamano), c);
                return r.EsExito ? Results.Json(r.Valor, statusCode: StatusCodes.Status200OK) : TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");
            })
            .WithName("listarPedidos").Produces<PaginaPedidosDto>();
        foreach (var estado in new[] { 400, 401, 500 }) listar.ProducesProblem(estado);

        var obtener = grupo.MapGet("/{id:guid}", async (Guid id, ISender e, HttpContext h, CancellationToken c) =>
            {
                var r = await e.Send(new ObtenerPedidoQuery(Usuario(h), id), c);
                return r.EsExito ? Results.Json(r.Valor, statusCode: StatusCodes.Status200OK) : TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");
            })
            .WithName("obtenerPedido").Produces<PedidoDto>();
        foreach (var estado in new[] { 401, 404, 500 }) obtener.ProducesProblem(estado);

        return rutas;
    }

    // El claim `sub` lo emite el servidor al iniciar sesión (Guid de la usuaria); sin sesión la ruta ya respondió 401.
    private static Guid Usuario(HttpContext h) => Guid.Parse(h.User.FindFirstValue("sub")!);
}
