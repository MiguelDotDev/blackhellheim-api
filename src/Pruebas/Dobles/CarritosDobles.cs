using BlackHellHeim.Aplicacion.Carritos;
using BlackHellHeim.Aplicacion.Precios;
using BlackHellHeim.Dominio.Carritos;

namespace BlackHellHeim.Pruebas.Dobles;

/// <summary>Repositorio en memoria con un catálogo mínimo (diseños, variantes y su relación) y el mismo contrato que el de SQL Server.</summary>
public sealed class RepositorioCarritosEnMemoria : IRepositorioCarritos
{
    public sealed record DisenoFalso(Guid Id, string Slug, string Nombre, bool Publicado);

    public sealed record VarianteFalsa(Guid Id, string Color, string Talla, decimal CostoBaseUsd, bool Activa);

    public Dictionary<Guid, Carrito> Carritos { get; } = [];
    public List<DisenoFalso> Disenos { get; } = [];
    public Dictionary<Guid, VarianteFalsa> Variantes { get; } = [];
    public List<(Guid Diseno, Guid Variante)> Pares { get; } = [];

    /// <summary>Cuántos guardados siguientes responden «otra petición ganó» (conflicto de unicidad).</summary>
    public int ConflictosPendientes { get; set; }
    public int Guardados { get; private set; }
    public int Detallados { get; private set; }

    public DisenoFalso AgregarDiseno(string slug, bool publicado = true)
    {
        var d = new DisenoFalso(Guid.NewGuid(), slug, "Diseño " + slug, publicado);
        Disenos.Add(d);
        return d;
    }

    public VarianteFalsa AgregarVariante(string color = "Black", string talla = "M", decimal costo = 10m, bool activa = true)
    {
        var v = new VarianteFalsa(Guid.NewGuid(), color, talla, costo, activa);
        Variantes[v.Id] = v;
        return v;
    }

    public void Relacionar(DisenoFalso d, VarianteFalsa v) => Pares.Add((d.Id, v.Id));

    public void Desactivar(VarianteFalsa v) => Variantes[v.Id] = v with { Activa = false };

    public void Despublicar(DisenoFalso d) => Disenos[Disenos.FindIndex(x => x.Id == d.Id)] = d with { Publicado = false };

    public Task<Carrito?> ObtenerAsync(Guid usuarioId, CancellationToken cancelacion) =>
        Task.FromResult(Carritos.GetValueOrDefault(usuarioId));

    public Task<Carrito> ObtenerOCrearAsync(Guid usuarioId, CancellationToken cancelacion)
    {
        if (!Carritos.TryGetValue(usuarioId, out var c)) c = Carrito.Crear(usuarioId, DateTimeOffset.UnixEpoch);
        return Task.FromResult(c);
    }

    public Task<bool> GuardarAsync(Carrito carrito, CancellationToken cancelacion)
    {
        if (ConflictosPendientes > 0)
        {
            ConflictosPendientes--;
            return Task.FromResult(false);
        }

        Guardados++;
        Carritos[carrito.UsuarioId] = carrito;
        return Task.FromResult(true);
    }

    public Task<ResolucionLinea> ResolverAsync(string disenoSlug, Guid varianteId, CancellationToken cancelacion)
    {
        var d = Disenos.FirstOrDefault(x => x.Slug == disenoSlug);
        var v = Variantes.GetValueOrDefault(varianteId);
        return Task.FromResult(new ResolucionLinea(d?.Id, d?.Publicado ?? false, v is not null, v?.Activa ?? false,
            d is not null && Pares.Contains((d.Id, varianteId))));
    }

    public Task<IReadOnlyList<DetalleLinea>> DetallarAsync(IReadOnlyCollection<(Guid DisenoId, Guid VarianteId)> pares, CancellationToken cancelacion)
    {
        Detallados++;
        IReadOnlyList<DetalleLinea> lista = [.. pares.Select(p =>
        {
            var d = Disenos.First(x => x.Id == p.DisenoId);
            var v = Variantes[p.VarianteId];
            return new DetalleLinea(d.Id, v.Id, d.Slug, d.Nombre, v.Color, v.Talla, v.CostoBaseUsd,
                d.Publicado && v.Activa && Pares.Contains((d.Id, v.Id)));
        })];
        return Task.FromResult(lista);
    }

    public Task VaciarAsync(Guid usuarioId, CancellationToken cancelacion)
    {
        Carritos.Remove(usuarioId);
        return Task.CompletedTask;
    }

    /// <summary>Id de Printful de cada variante falsa; por omisión 1000 + orden de alta.</summary>
    public Dictionary<Guid, int> IdsProveedor { get; } = [];

    public Task<IReadOnlyDictionary<Guid, int>> IdsProveedorAsync(IReadOnlyCollection<Guid> varianteIds, CancellationToken cancelacion) =>
        Task.FromResult<IReadOnlyDictionary<Guid, int>>(varianteIds.Where(Variantes.ContainsKey)
            .ToDictionary(id => id, id => IdsProveedor.TryGetValue(id, out var p) ? p : 1000 + Variantes.Keys.ToList().IndexOf(id)));
}

/// <summary>Motor de precios falso: precio final = costo base × 20; sin tipo de cambio devuelve null (el llamador responde 503).</summary>
public sealed class CalculadoraPreciosFalsa : ICalculadoraPrecios
{
    public bool HayTipoCambio { get; set; } = true;
    public decimal TipoCambio { get; set; } = 20m;
    public decimal Colchon { get; set; }
    public int Preparaciones { get; private set; }

    public Task<ICalculoDePrecios?> PrepararAsync(CancellationToken cancelacion)
    {
        Preparaciones++;
        return Task.FromResult<ICalculoDePrecios?>(HayTipoCambio ? new Calculo(this) : null);
    }

    private sealed class Calculo(CalculadoraPreciosFalsa f) : ICalculoDePrecios
    {
        public DesglosePrecioDto Calcular(decimal costoBaseUsd) =>
            new(costoBaseUsd, 0m, f.TipoCambio, new DateOnly(2026, 12, 1), false, f.Colchon, 0m, 0m,
                costoBaseUsd * 20m, costoBaseUsd * 20m, costoBaseUsd * 20m);
    }
}
