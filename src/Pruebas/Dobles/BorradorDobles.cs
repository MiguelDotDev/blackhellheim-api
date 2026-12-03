using BlackHellHeim.Aplicacion.Disenos;
using BlackHellHeim.Aplicacion.Impresion;
using BlackHellHeim.Aplicacion.Mockups;
using BlackHellHeim.Aplicacion.Pedidos;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;

namespace BlackHellHeim.Pruebas.Dobles;

/// <summary>Printful de pedidos en memoria, seguro entre hilos.</summary>
public sealed class ProveedorPedidosFalso : IProveedorImpresion
{
    private readonly object _llave = new();
    public Dictionary<string, PedidoProveedor> Remotos { get; } = [];
    public List<SolicitudPedidoProveedor> Creaciones { get; } = [];
    public List<string> Confirmaciones { get; } = [];
    public Exception? FalloAlCrear { get; set; }
    public Exception? FalloAlConfirmar { get; set; }
    /// <summary>El proveedor guarda el pedido pero la respuesta se pierde o lo rechaza como repetido.</summary>
    public bool GuardaAunqueFalle { get; set; }

    public async Task<PedidoProveedor?> ObtenerPedidoPorExternalIdAsync(string externalId, CancellationToken cancelacion)
    {
        await Task.Delay(20, cancelacion);
        lock (_llave) return Remotos.GetValueOrDefault(externalId);
    }

    public Task<PedidoProveedor> CrearPedidoBorradorAsync(SolicitudPedidoProveedor solicitud, CancellationToken cancelacion)
    {
        lock (_llave)
        {
            if (FalloAlCrear is not null && !GuardaAunqueFalle) throw FalloAlCrear;
            Creaciones.Add(solicitud);
            var p = new PedidoProveedor((100 + Creaciones.Count).ToString(), "draft");
            Remotos[solicitud.ExternalId] = p;
            if (FalloAlCrear is not null) throw FalloAlCrear;
            return Task.FromResult(p);
        }
    }

    public Task ConfirmarPedidoAsync(string externalId, CancellationToken cancelacion)
    {
        if (FalloAlConfirmar is not null) throw FalloAlConfirmar;
        lock (_llave)
        {
            Confirmaciones.Add(externalId);
            Remotos[externalId] = Remotos[externalId] with { Estado = "pending" };
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ProductoPrintfulDto>> ListarProductosAsync(string categoria, int pagina, int tamano, CancellationToken cancelacion) => throw new NotSupportedException();
    public Task<ProductoPrintfulDto?> ObtenerProductoAsync(int id, CancellationToken cancelacion) => throw new NotSupportedException();
    public Task<IReadOnlyList<VariantePrintfulDto>?> ListarVariantesAsync(int productoId, string tecnica, string pais, CancellationToken cancelacion) => throw new NotSupportedException();
    public Task<string> CrearTareaMockupAsync(SolicitudMockup solicitud, CancellationToken cancelacion) => throw new NotSupportedException();
    public Task<ResultadoTareaMockup?> ConsultarTareaMockupAsync(string tareaId, CancellationToken cancelacion) => throw new NotSupportedException();
    public Task<byte[]?> DescargarImagenAsync(Uri url, long maxBytes, CancellationToken cancelacion) => throw new NotSupportedException();
    public Task<IReadOnlyList<TarifaProveedor>> CotizarEnvioAsync(SolicitudCotizacion solicitud, CancellationToken cancelacion) => throw new NotSupportedException();
}

public sealed class RepositorioBorradoresEnMemoria : IRepositorioBorradores
{
    public List<BorradorPedido> Borradores { get; } = [];

    public Task<BorradorPedido?> ObtenerAsync(Guid pedidoId, CancellationToken cancelacion) => Task.FromResult(Borradores.FirstOrDefault(b => b.PedidoId == pedidoId));

    public Task<bool> GuardarAsync(BorradorPedido borrador, CancellationToken cancelacion)
    {
        if (!Borradores.Contains(borrador)) Borradores.Add(borrador);
        return Task.FromResult(true);
    }
}

public sealed class DisenosSoloLectura : IRepositorioDisenos
{
    public List<Diseno> Disenos { get; } = [];

    public Task<Diseno?> ObtenerAsync(Guid id, CancellationToken cancelacion) => Task.FromResult(Disenos.FirstOrDefault(d => d.Id == id));
    public Task<bool> ExisteNombreOSlugAsync(string nombre, string slug, Guid? excepto, CancellationToken cancelacion) => throw new NotSupportedException();
    public Task<ArchivoArte?> ObtenerArteAsync(Guid id, CancellationToken cancelacion) => throw new NotSupportedException();
    public Task<IReadOnlyList<Variante>> ObtenerOCrearVariantesAsync(IReadOnlyList<VarianteDisenoDto> variantes, CancellationToken cancelacion) => throw new NotSupportedException();
    public void Agregar(Diseno diseno) => throw new NotSupportedException();
    public Task<ResultadoGuardado> GuardarAsync(Diseno diseno, byte[]? versionEsperada, CancellationToken cancelacion) => throw new NotSupportedException();
    public Task<(IReadOnlyList<Diseno> Elementos, int Total)> ListarAsync(EstadoDiseno? estado, int pagina, int tamano, CancellationToken cancelacion) => throw new NotSupportedException();
}

public sealed class RepositorioSalidaEnMemoria : IRepositorioSalida
{
    public sealed class Mensaje
    {
        public Guid Id { get; } = Guid.NewGuid();
        public string Carga { get; init; } = "";
        public int Intentos { get; set; }
        public DateTimeOffset? Procesado { get; set; }
        public DateTimeOffset? Proximo { get; set; }
        public string? Error { get; set; }
    }

    public List<Mensaje> Mensajes { get; } = [];

    public Mensaje Agregar(string carga)
    {
        var m = new Mensaje { Carga = carga };
        Mensajes.Add(m);
        return m;
    }

    public Task<IReadOnlyList<MensajePendiente>> ListarVencidosAsync(string tipo, DateTimeOffset ahora, int maximo, CancellationToken cancelacion) =>
        Task.FromResult<IReadOnlyList<MensajePendiente>>([.. Mensajes.Where(m => m.Procesado is null && (m.Proximo is null || m.Proximo <= ahora))
            .Take(maximo).Select(m => new MensajePendiente(m.Id, m.Carga, m.Intentos))]);

    public Task<bool> ReclamarAsync(Guid id, int intentosLeidos, DateTimeOffset ahora, DateTimeOffset apartadoHasta, CancellationToken cancelacion)
    {
        var m = Mensajes.Single(x => x.Id == id);
        if (m.Intentos != intentosLeidos || m.Procesado is not null) return Task.FromResult(false);
        (m.Intentos, m.Proximo) = (intentosLeidos + 1, apartadoHasta);
        return Task.FromResult(true);
    }

    public Task AnotarAsync(Guid id, int intentos, DateTimeOffset? procesado, DateTimeOffset? proximo, string? error, CancellationToken cancelacion)
    {
        var m = Mensajes.Single(x => x.Id == id);
        if (m.Intentos == intentos) (m.Procesado, m.Proximo, m.Error) = (procesado, proximo, error);
        return Task.CompletedTask;
    }
}
