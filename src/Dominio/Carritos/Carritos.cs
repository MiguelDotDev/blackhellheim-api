using BlackHellHeim.Dominio.Disenos;

namespace BlackHellHeim.Dominio.Carritos;

/// <summary>Límites del carrito (configurables; la base impone además 1 a 10 unidades por línea).</summary>
public sealed record LimitesCarrito(int MaxLineas, int MaxCantidad);

/// <summary>Línea del carrito: la identidad es la pareja diseño + variante (las variantes se comparten entre diseños).</summary>
public sealed class LineaCarrito
{
    private LineaCarrito() { }

    public Guid Id { get; private set; }
    public Guid CarritoId { get; private set; }
    public Guid DisenoId { get; private set; }
    public Guid VarianteId { get; private set; }
    public byte Cantidad { get; internal set; }

    internal static LineaCarrito Crear(Guid carritoId, Guid disenoId, Guid varianteId, int cantidad) =>
        new() { Id = Guid.NewGuid(), CarritoId = carritoId, DisenoId = disenoId, VarianteId = varianteId, Cantidad = (byte)cantidad };
}

/// <summary>Carrito de una usuaria. No guarda precios: se calculan al consultar (principio V).</summary>
public sealed class Carrito
{
    private readonly List<LineaCarrito> _lineas = [];

    private Carrito() { }

    public Guid Id { get; private set; }
    public Guid UsuarioId { get; private set; }
    public DateTimeOffset ActualizadoUtc { get; private set; }
    public IReadOnlyList<LineaCarrito> Lineas => _lineas;

    public static Carrito Crear(Guid usuarioId, DateTimeOffset ahora) => new() { Id = Guid.NewGuid(), UsuarioId = usuarioId, ActualizadoUtc = ahora };

    /// <summary>Crea o actualiza la línea; cantidad 0 la elimina (si no existía, no hace nada).</summary>
    public void Fijar(Guid disenoId, Guid varianteId, int cantidad, LimitesCarrito limites, DateTimeOffset ahora)
    {
        if (cantidad < 0 || cantidad > limites.MaxCantidad)
            throw new ReglaDeNegocioException("cantidad_invalida", $"La cantidad debe estar entre 0 y {limites.MaxCantidad}.");
        var linea = Buscar(disenoId, varianteId);
        if (cantidad == 0)
        {
            if (linea is not null) _lineas.Remove(linea);
        }
        else if (linea is not null) linea.Cantidad = (byte)cantidad;
        else Agregar(disenoId, varianteId, cantidad, limites);

        ActualizadoUtc = ahora;
    }

    /// <summary>Suma a la línea (la crea si no existe) con tope en <see cref="LimitesCarrito.MaxCantidad"/>; devuelve la cantidad resultante.</summary>
    public int Sumar(Guid disenoId, Guid varianteId, int cantidad, LimitesCarrito limites, DateTimeOffset ahora)
    {
        if (cantidad < 1 || cantidad > limites.MaxCantidad)
            throw new ReglaDeNegocioException("cantidad_invalida", $"La cantidad debe estar entre 1 y {limites.MaxCantidad}.");
        var linea = Buscar(disenoId, varianteId);
        if (linea is null) Agregar(disenoId, varianteId, cantidad, limites);
        else linea.Cantidad = (byte)Math.Min(linea.Cantidad + cantidad, limites.MaxCantidad);

        ActualizadoUtc = ahora;
        return Buscar(disenoId, varianteId)!.Cantidad;
    }

    public void Vaciar(DateTimeOffset ahora)
    {
        _lineas.Clear();
        ActualizadoUtc = ahora;
    }

    private LineaCarrito? Buscar(Guid disenoId, Guid varianteId) => _lineas.Find(l => l.DisenoId == disenoId && l.VarianteId == varianteId);

    private void Agregar(Guid disenoId, Guid varianteId, int cantidad, LimitesCarrito limites)
    {
        if (_lineas.Count >= limites.MaxLineas)
            throw new ReglaDeNegocioException("limite_lineas", $"El carrito admite como máximo {limites.MaxLineas} líneas distintas.");
        _lineas.Add(LineaCarrito.Crear(Id, disenoId, varianteId, cantidad));
    }
}
