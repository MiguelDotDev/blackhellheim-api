using System.Security.Claims;
using BlackHellHeim.Api.Comun;
using BlackHellHeim.Aplicacion.Comun.CasosDeUso;
using BlackHellHeim.Aplicacion.Deseos;
using Mediator;

namespace BlackHellHeim.Api.Endpoints;

/// <summary>Lista de deseos (<c>specs/036-lista-deseos/contratos/openapi.yaml</c>): siempre la de la usuaria de la sesión.</summary>
public static class DeseosEndpoints
{
    public static IEndpointRouteBuilder MapearDeseos(this IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/deseos").RequireAuthorization();

        grupo.MapGet("", async (int? pagina, int? tamano, ISender e, HttpContext h, CancellationToken c) =>
            {
                var r = await e.Send(new ListarDeseosQuery(Usuario(h), pagina, tamano), c);
                return r.EsExito ? Results.Ok(r.Valor) : Error(r, h);
            })
            .WithName("listarDeseos").Produces<PaginaDeseosDto>().ProducesProblem(400).ProducesProblem(401).ProducesProblem(500);

        grupo.MapPut("/{disenoSlug}", async (string disenoSlug, ISender e, HttpContext h, CancellationToken c) =>
            {
                var r = await e.Send(new AgregarDeseoComando(Usuario(h), disenoSlug), c);
                return r.EsExito ? Results.NoContent() : Error(r, h);
            })
            .WithName("agregarDeseo").Produces(204).ProducesProblem(401).ProducesProblem(404).ProducesProblem(409).ProducesProblem(500);

        grupo.MapDelete("/{disenoSlug}", async (string disenoSlug, ISender e, HttpContext h, CancellationToken c) =>
            {
                var r = await e.Send(new QuitarDeseoComando(Usuario(h), disenoSlug), c);
                return r.EsExito ? Results.NoContent() : Error(r, h);
            })
            .WithName("quitarDeseo").Produces(204).ProducesProblem(401).ProducesProblem(500);

        return rutas;
    }

    private static Guid Usuario(HttpContext h) => Guid.Parse(h.User.FindFirstValue("sub")!);

    private static IResult Error<T>(ResultadoCasoDeUso<T> r, HttpContext h) => TraductorProblemas.Traducir(r.Error!, h.Request.Path.Value ?? "/");
}
