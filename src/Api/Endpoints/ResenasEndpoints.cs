using System.Security.Claims;
using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Resenas;
using BlackHellHeim.Dominio.Autenticacion;
using Mediator;

namespace BlackHellHeim.Api.Endpoints;

/// <summary>Reseñas (<c>specs/037-resenas/contratos/openapi.yaml</c>): lectura pública, «la mía» con sesión y moderación de la administradora.</summary>
public static class ResenasEndpoints
{
    public static IEndpointRouteBuilder MapearResenas(this IEndpointRouteBuilder rutas)
    {
        var publicas = rutas.MapGroup("/catalogo/playeras/{slug}/resenas");

        publicas.MapGet("", async (string slug, int? pagina, int? tamano, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ListarResenasQuery(slug, pagina, tamano), c), h))
            .AllowAnonymous().WithName("listarResenas").Produces<PaginaResenasDto>().Errores(400, 404);

        var mia = publicas.MapGroup("/mia").RequireAuthorization();

        mia.MapGet("", async (string slug, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ObtenerMiResenaQuery(Usuario(h), slug), c), h))
            .WithName("obtenerMiResena").Produces<MiResenaDto>().Errores(401, 404);

        mia.MapPut("", async (string slug, ResenaSolicitud cuerpo, ISender e, HttpContext h, CancellationToken c) =>
                SinContenido(await e.Send(new GuardarResenaComando(Usuario(h), slug, cuerpo), c), h))
            .RequireRateLimiting(RegistroResenas.LimiteEscritura)
            .WithName("guardarMiResena").Produces(204).Errores(400, 401, 403, 404, 429);

        mia.MapDelete("", async (string slug, ISender e, HttpContext h, CancellationToken c) =>
                SinContenido(await e.Send(new BorrarResenaComando(Usuario(h), slug), c), h))
            .WithName("borrarMiResena").Produces(204).Errores(401);

        var admin = rutas.MapGroup("/admin/resenas").RequireAuthorization(p => p.RequireRole(Roles.Administrador));

        admin.MapGet("", async (int? pagina, int? tamano, bool? oculta, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ListarResenasAdminQuery(oculta, pagina, tamano), c), h))
            .WithName("listarResenasAdmin").Produces<PaginaResenasAdminDto>().Errores(400, 401, 403);

        admin.MapPost("/{id:guid}/ocultar", async (Guid id, ISender e, HttpContext h, CancellationToken c) =>
                SinContenido(await e.Send(new CambiarOcultaComando(id, true), c), h))
            .WithName("ocultarResena").Produces(204).Errores(401, 403, 404);

        admin.MapPost("/{id:guid}/mostrar", async (Guid id, ISender e, HttpContext h, CancellationToken c) =>
                SinContenido(await e.Send(new CambiarOcultaComando(id, false), c), h))
            .WithName("mostrarResena").Produces(204).Errores(401, 403, 404);

        return rutas;
    }

    private static Guid Usuario(HttpContext h) => Guid.Parse(h.User.FindFirstValue("sub")!);

    private static IResult Responder<T>(ResultadoCasoDeUso<T> r, HttpContext h) =>
        r.EsExito ? Results.Ok(r.Valor) : Error(r, h);

    private static IResult SinContenido(ResultadoCasoDeUso<bool> r, HttpContext h) => r.EsExito ? Results.NoContent() : Error(r, h);

    private static IResult Error<T>(ResultadoCasoDeUso<T> r, HttpContext h) => TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");

    private static void Errores(this RouteHandlerBuilder b, params int[] estados)
    {
        foreach (var estado in estados.Append(500)) b.ProducesProblem(estado);
    }
}
