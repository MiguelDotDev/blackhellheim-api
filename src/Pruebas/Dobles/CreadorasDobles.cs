using BlackHellHeim.Aplicacion.Creadoras;
using BlackHellHeim.Dominio.Creadoras;

namespace BlackHellHeim.Pruebas.Dobles;

/// <summary>Repositorio de códigos en memoria con el mismo contrato que el de SQL Server (código único).</summary>
public sealed class RepositorioCodigosEnMemoria : IRepositorioCodigosCreadora
{
    public List<CodigoCreadora> Codigos { get; } = [];
    public HashSet<string> Inactivos { get; } = [];
    public int Consultas { get; private set; }

    public CodigoCreadora Agregar(string codigo, string nombre = "Creadora Secreta", DateTimeOffset? creado = null)
    {
        var c = CodigoCreadora.Crear(codigo, nombre, creado ?? DateTimeOffset.UtcNow);
        Codigos.Add(c);
        return c;
    }

    public Task<bool> EstaDisponibleAsync(string codigo, CancellationToken cancelacion)
    {
        Consultas++;
        return Task.FromResult(!Inactivos.Contains(codigo) && Codigos.Any(c => c.Codigo == codigo));
    }

    public Task<bool> CrearAsync(CodigoCreadora codigo, CancellationToken cancelacion)
    {
        if (Codigos.Any(c => c.Codigo == codigo.Codigo)) return Task.FromResult(false);
        Codigos.Add(codigo);
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<CodigoCreadora>> ListarTodosAsync(CancellationToken cancelacion) =>
        Task.FromResult<IReadOnlyList<CodigoCreadora>>([.. Codigos.OrderBy(c => c.Codigo, StringComparer.Ordinal)]);

    public Task<(IReadOnlyList<CodigoCreadora> Codigos, int Total)> ListarAsync(int pagina, int tamano, CancellationToken cancelacion)
    {
        IReadOnlyList<CodigoCreadora> lista = [.. Codigos.OrderByDescending(c => c.CreadoUtc).ThenBy(c => c.Codigo, StringComparer.Ordinal)
            .Skip((int)Math.Min((long)(pagina - 1) * tamano, Codigos.Count)).Take(tamano)];
        return Task.FromResult((lista, Codigos.Count));
    }
}
