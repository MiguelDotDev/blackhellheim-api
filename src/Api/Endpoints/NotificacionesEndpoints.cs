using System.Security.Claims;
using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Notificaciones;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace BlackHellHeim.Api.Endpoints;

/// <summary>Bandeja y suscripciones push (<c>specs/035-notificaciones/contratos/openapi.yaml</c>); todo con sesión.</summary>
public static class NotificacionesEndpoints
{
    public static IEndpointRouteBuilder MapearNotificaciones(this IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/notificaciones").RequireAuthorization();

        grupo.MapGet("", async (int? pagina, int? tamano, bool? soloNoLeidas, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ListarNotificacionesQuery(Usuario(h), pagina, tamano, soloNoLeidas ?? false), c), h))
            .WithName("listarNotificaciones").Produces<PaginaNotificacionesDto>().Errores(400, 401);

        grupo.MapPost("/{id:guid}/leer", async (Guid id, ISender e, HttpContext h, CancellationToken c) =>
                SinContenido(await e.Send(new LeerNotificacionComando(Usuario(h), id), c), h))
            .WithName("leerNotificacion").Produces(204).Errores(401, 404);

        grupo.MapPost("/leer-todas", async (ISender e, HttpContext h, CancellationToken c) =>
                SinContenido(await e.Send(new LeerTodasComando(Usuario(h)), c), h))
            .WithName("leerTodasLasNotificaciones").Produces(204).Errores(401);

        grupo.MapGet("/push/clave-publica", async (ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ObtenerClavePushQuery(), c), h))
            .WithName("obtenerClavePush").Produces<ClavePushDto>().Errores(401, 404);

        grupo.MapPost("/push/suscripcion", async (SuscripcionPushSolicitud cuerpo, ISender e, HttpContext h, CancellationToken c) =>
                SinContenido(await e.Send(new SuscribirPushComando(Usuario(h), cuerpo), c), h))
            .WithName("guardarSuscripcionPush").Produces(204).Errores(400, 401);

        grupo.MapDelete("/push/suscripcion", async ([FromBody] BajaPushSolicitud cuerpo, ISender e, HttpContext h, CancellationToken c) =>
                SinContenido(await e.Send(new DesuscribirPushComando(Usuario(h), cuerpo), c), h))
            .WithName("borrarSuscripcionPush").Produces(204).Errores(400, 401);

        return rutas;
    }

    private static Guid Usuario(HttpContext h) => Guid.Parse(h.User.FindFirstValue("sub")!);

    private static IResult Responder<T>(ResultadoCasoDeUso<T> r, HttpContext h) => r.EsExito ? Results.Ok(r.Valor) : Error(r, h);

    private static IResult SinContenido(ResultadoCasoDeUso<bool> r, HttpContext h) => r.EsExito ? Results.NoContent() : Error(r, h);

    private static IResult Error<T>(ResultadoCasoDeUso<T> r, HttpContext h) => TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");

    private static void Errores(this RouteHandlerBuilder b, params int[] estados)
    {
        foreach (var estado in estados.Append(500)) b.ProducesProblem(estado);
    }
}
