using System.Security.Claims;
using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using Mediator;

namespace BlackHellHeim.Api.Endpoints;

/// <summary>Carrito del servidor (<c>specs/024-carrito-servidor/contratos/openapi.yaml</c>): todas las rutas exigen sesión y el precio lo calcula siempre el servidor.</summary>
public static class CarritoEndpoints
{
    public static IEndpointRouteBuilder MapearCarrito(this IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/carrito").RequireAuthorization();

        grupo.MapGet("", async (ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ObtenerCarritoQuery(Usuario(h)), c), h))
            .WithName("obtenerCarrito").Produces<CarritoDto>().Errores(401, 503);

        grupo.MapPut("/lineas/{disenoSlug}/{varianteId:guid}", async (string disenoSlug, Guid varianteId, FijarLineaSolicitud cuerpo, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new FijarLineaCarritoComando(Usuario(h), disenoSlug, varianteId, cuerpo.Cantidad), c), h))
            .WithName("fijarLineaCarrito").Produces<CarritoDto>().Errores(400, 401, 503);

        grupo.MapDelete("", async (ISender e, HttpContext h, CancellationToken c) =>
            {
                var r = await e.Send(new VaciarCarritoComando(Usuario(h)), c);
                return r.EsExito ? Results.NoContent() : TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");
            })
            .WithName("vaciarCarrito").Produces(204).Errores(401);

        grupo.MapPost("/fusionar", async (FusionarSolicitud cuerpo, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new FusionarCarritoComando(Usuario(h), cuerpo.Lineas), c), h))
            .WithName("fusionarCarrito").Produces<FusionResultadoDto>().Errores(400, 401, 503);

        return rutas;
    }

    // El claim `sub` lo emite el servidor al iniciar sesión (Guid de la usuaria); sin sesión la ruta ya respondió 401.
    private static Guid Usuario(HttpContext h) => Guid.Parse(h.User.FindFirstValue("sub")!);

    private static IResult Responder<T>(ResultadoCasoDeUso<T> r, HttpContext h) =>
        r.EsExito ? Results.Json(r.Valor, statusCode: StatusCodes.Status200OK)
            : TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");

    private static RouteHandlerBuilder Errores(this RouteHandlerBuilder b, params int[] estados)
    {
        foreach (var estado in estados.Append(500)) b.ProducesProblem(estado);
        return b;
    }
}
