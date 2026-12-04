using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Creadoras;
using BlackHellHeim.Dominio.Autenticacion;
using Mediator;

namespace BlackHellHeim.Api.Endpoints;

/// <summary>Códigos de creadora (<c>specs/031-codigo-creadora/contratos/openapi.yaml</c>). El código viaja en el cuerpo, nunca en la URL.</summary>
public static class CodigosCreadoraEndpoints
{
    public static IEndpointRouteBuilder MapearCodigosCreadora(this IEndpointRouteBuilder rutas)
    {
        rutas.MapPost("/codigos-creadora/validar", async (ValidarCodigoSolicitud cuerpo, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ValidarCodigoCreadoraQuery(cuerpo.Codigo), c), h))
            .RequireAuthorization().RequireRateLimiting(RegistroCreadoras.LimiteValidacion)
            .WithName("validarCodigoCreadora").Produces<CodigoValidoDto>().Errores(400, 401, 429, 503);

        var admin = rutas.MapGroup("/admin/codigos-creadora").RequireAuthorization(p => p.RequireRole(Roles.Administrador));

        admin.MapGet("", async (int? pagina, int? tamano, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new ListarCodigosCreadoraQuery(pagina, tamano), c), h))
            .WithName("listarCodigosCreadora").Produces<PaginaCodigosCreadoraDto>().Errores(400, 401, 403);

        admin.MapPost("", async (CrearCodigoCreadoraSolicitud cuerpo, ISender e, HttpContext h, CancellationToken c) =>
                Responder(await e.Send(new CrearCodigoCreadoraComando(cuerpo), c), h, StatusCodes.Status201Created))
            .WithName("crearCodigoCreadora").Produces<CodigoCreadoraDto>(StatusCodes.Status201Created).Errores(400, 401, 403, 409);

        return rutas;
    }

    private static IResult Responder<T>(ResultadoCasoDeUso<T> r, HttpContext h, int exito = StatusCodes.Status200OK) =>
        r.EsExito ? Results.Json(r.Valor, statusCode: exito) : TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");

    private static void Errores(this RouteHandlerBuilder b, params int[] estados)
    {
        foreach (var estado in estados.Append(500)) b.ProducesProblem(estado);
    }
}
