using BlackHellHeim.Dominio.Disenos;

namespace BlackHellHeim.Dominio.Pedidos;

public enum EstadoPedido { PendientePago, Pagado, EnProduccion, Enviado, Entregado, Cancelado, Reembolsado }

public sealed record DomicilioPedido(string Destinatario, string Telefono, string Calle, string Ciudad, string Estado, string CodigoPostal);

public sealed record EnvioPedido(string MetodoId, string Nombre, int DiasMinimos, int DiasMaximos, decimal CostoMxn);

public sealed record LineaNuevaPedido(Guid DisenoId, Guid VarianteId, int Cantidad, decimal PrecioUnitarioMxn);

/// <summary>Línea del pedido: la pareja (diseño, variante) y la fotografía del precio unitario en MXN.</summary>
public sealed class LineaPedido
{
    private LineaPedido() { }

    public Guid Id { get; private set; }
    public Guid PedidoId { get; private set; }
    public Guid DisenoId { get; private set; }
    public Guid VarianteId { get; private set; }
    public byte Cantidad { get; private set; }
    public decimal PrecioUnitarioMxn { get; internal set; }

    internal static LineaPedido Crear(Guid pedidoId, LineaNuevaPedido l) => new()
    {
        Id = Guid.NewGuid(), PedidoId = pedidoId, DisenoId = l.DisenoId, VarianteId = l.VarianteId, Cantidad = (byte)l.Cantidad, PrecioUnitarioMxn = l.PrecioUnitarioMxn
    };
}

/// <summary>Un paquete enviado (HU-32): uno por <c>shipment.id</c> de Printful.</summary>
public sealed record DatosEnvio(string EnvioId, string? Transportista, string? Numero, string? UrlRastreo, DateTimeOffset EnviadoUtc);

public enum ResultadoEnvio { Registrado, Repetido, Ignorado }

/// <summary>Seguimiento de un paquete. Los campos opcionales ya vienen saneados (<see cref="Pedido.RegistrarEnvio"/>).</summary>
public sealed class SeguimientoEnvio(
    Guid id, Guid pedidoId, string envioIdExterno, string? transportista, string? numero, string? urlRastreo, DateTimeOffset enviadoUtc)
{
    public const int MaxTexto = 100;
    public const int MaxUrl = 500;

    public Guid Id { get; private set; } = id;
    public Guid PedidoId { get; private set; } = pedidoId;
    public string EnvioIdExterno { get; private set; } = envioIdExterno;
    public string? Transportista { get; private set; } = transportista;
    public string? Numero { get; private set; } = numero;
    public string? UrlRastreo { get; private set; } = urlRastreo;
    public DateTimeOffset EnviadoUtc { get; private set; } = enviadoUtc;

    /// <summary>Solo https, absoluta, sin credenciales y de longitud acotada; si no, null (la web la abre como enlace externo).</summary>
    internal static string? UrlSegura(string? url) =>
        url is { Length: > 0 and <= MaxUrl } && Uri.TryCreate(url, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0 ? url : null;

    internal static string? TextoAcotado(string? texto) =>
        texto?.Trim() is { Length: > 0 and <= MaxTexto } t ? t : null;
}

public sealed class Pedido
{
    private readonly List<LineaPedido> _lineas = [];
    private readonly List<SeguimientoEnvio> _seguimientos = [];

    private Pedido() { }

    public Guid Id { get; private set; }
    public Guid UsuarioId { get; private set; }
    public EstadoPedido Estado { get; private set; }
    public string ClaveIdempotencia { get; private set; } = "";
    public string HuellaCuerpo { get; private set; } = "";
    public decimal SubtotalMxn { get; private set; }
    public decimal EnvioMxn { get; private set; }
    public decimal TotalMxn { get; private set; }
    public string MetodoEnvioId { get; private set; } = "";
    public string MetodoEnvioNombre { get; private set; } = "";
    public int DiasEnvioMin { get; private set; }
    public int DiasEnvioMax { get; private set; }
    public string DestinatarioNombre { get; private set; } = "";
    public string Telefono { get; private set; } = "";
    public string Calle { get; private set; } = "";
    public string Ciudad { get; private set; } = "";
    public string EstadoDomicilio { get; private set; } = "";
    public string CodigoPostal { get; private set; } = "";
    public DateTimeOffset CreadoUtc { get; private set; }
    public DateTimeOffset? PagadoUtc { get; private set; }
    public DateTimeOffset ActualizadoUtc { get; private set; }
    /// <summary>Código de creadora normalizado (HU-31); se fija al crear y no participa en los montos.</summary>
    public string? CodigoCreadora { get; private set; }
    public IReadOnlyList<LineaPedido> Lineas => _lineas;
    public IReadOnlyList<SeguimientoEnvio> Seguimientos => _seguimientos;

    public static Pedido Crear(Guid usuarioId, string clave, string huella, IReadOnlyList<LineaNuevaPedido> lineas, EnvioPedido envio, DomicilioPedido domicilio, DateTimeOffset ahora, string? codigoCreadora = null)
    {
        ValidarLineas(lineas);
        var p = new Pedido
        {
            Id = Guid.NewGuid(), UsuarioId = usuarioId, Estado = EstadoPedido.PendientePago, ClaveIdempotencia = clave, HuellaCuerpo = huella,
            DestinatarioNombre = domicilio.Destinatario, Telefono = domicilio.Telefono, Calle = domicilio.Calle, Ciudad = domicilio.Ciudad,
            EstadoDomicilio = domicilio.Estado, CodigoPostal = domicilio.CodigoPostal, CreadoUtc = ahora, CodigoCreadora = codigoCreadora
        };
        p._lineas.AddRange(lineas.Select(l => LineaPedido.Crear(p.Id, l)));
        p.AplicarMontos(envio, ahora);
        return p;
    }

    /// <summary>true si cambió; false si ya estaba pagado (idempotente).</summary>
    public bool MarcarPagado(DateTimeOffset ahora)
    {
        if (Estado == EstadoPedido.Pagado) return false;
        Transicionar(EstadoPedido.Pagado, ahora, EstadoPedido.PendientePago);
        PagadoUtc = ahora;
        return true;
    }

    public void IniciarProduccion(DateTimeOffset ahora) => Transicionar(EstadoPedido.EnProduccion, ahora, EstadoPedido.Pagado);
    public void Enviar(DateTimeOffset ahora) => Transicionar(EstadoPedido.Enviado, ahora, EstadoPedido.EnProduccion);
    public void Entregar(DateTimeOffset ahora) => Transicionar(EstadoPedido.Entregado, ahora, EstadoPedido.Enviado);
    public void Cancelar(DateTimeOffset ahora) => Transicionar(EstadoPedido.Cancelado, ahora, EstadoPedido.PendientePago);
    public void Reembolsar(DateTimeOffset ahora) => Transicionar(EstadoPedido.Reembolsado, ahora, EstadoPedido.Pagado, EstadoPedido.EnProduccion);

    /// <summary>
    /// Registra un paquete enviado (HU-32). Pagado y EnProduccion pasan a Enviado; Enviado y Entregado solo suman el paquete
    /// (nunca retroceden); el resto lo ignora. El mismo paquete dos veces es <see cref="ResultadoEnvio.Repetido"/>.
    /// </summary>
    public ResultadoEnvio RegistrarEnvio(DatosEnvio d, DateTimeOffset ahora)
    {
        if (Estado is EstadoPedido.PendientePago or EstadoPedido.Cancelado or EstadoPedido.Reembolsado) return ResultadoEnvio.Ignorado;
        if (_seguimientos.Any(s => s.EnvioIdExterno == d.EnvioId)) return ResultadoEnvio.Repetido;
        _seguimientos.Add(new SeguimientoEnvio(Guid.NewGuid(), Id, d.EnvioId, SeguimientoEnvio.TextoAcotado(d.Transportista),
            SeguimientoEnvio.TextoAcotado(d.Numero), SeguimientoEnvio.UrlSegura(d.UrlRastreo), d.EnviadoUtc));
        if (Estado is EstadoPedido.Pagado or EstadoPedido.EnProduccion) Transicionar(EstadoPedido.Enviado, ahora, EstadoPedido.Pagado, EstadoPedido.EnProduccion);
        return ResultadoEnvio.Registrado;
    }

    /// <summary>Actualiza precios y envío con los vigentes; solo en <see cref="EstadoPedido.PendientePago"/>.</summary>
    public void Refrescar(IReadOnlyList<LineaNuevaPedido> precios, EnvioPedido envio, DateTimeOffset ahora)
    {
        if (Estado != EstadoPedido.PendientePago)
            throw new ReglaDeNegocioException("pedido_congelado", "El pedido ya no está pendiente de pago: sus montos están congelados.");
        foreach (var linea in _lineas)
            linea.PrecioUnitarioMxn = precios.First(x => x.DisenoId == linea.DisenoId && x.VarianteId == linea.VarianteId).PrecioUnitarioMxn;
        AplicarMontos(envio, ahora);
    }

    private static void ValidarLineas(IReadOnlyList<LineaNuevaPedido> lineas)
    {
        if (lineas.Count == 0) throw new ReglaDeNegocioException("pedido_sin_lineas", "El pedido necesita al menos una línea.");
        if (lineas.Any(l => l.Cantidad is < 1 or > 10)) throw new ReglaDeNegocioException("cantidad_invalida", "La cantidad de cada línea debe estar entre 1 y 10.");
    }

    private void AplicarMontos(EnvioPedido envio, DateTimeOffset ahora)
    {
        MetodoEnvioId = envio.MetodoId;
        MetodoEnvioNombre = envio.Nombre;
        DiasEnvioMin = envio.DiasMinimos;
        DiasEnvioMax = envio.DiasMaximos;
        SubtotalMxn = _lineas.Sum(l => l.PrecioUnitarioMxn * l.Cantidad);
        EnvioMxn = envio.CostoMxn;
        TotalMxn = SubtotalMxn + EnvioMxn;
        ActualizadoUtc = ahora;
    }

    private void Transicionar(EstadoPedido destino, DateTimeOffset ahora, params EstadoPedido[] desde)
    {
        if (!desde.Contains(Estado))
            throw new ReglaDeNegocioException("transicion_invalida", $"Un pedido {Estado} no puede pasar a {destino}.");
        Estado = destino;
        ActualizadoUtc = ahora;
    }
}

/// <summary>Mensaje de la tabla outbox (constitución VI): se escribe en la misma transacción que el cambio.</summary>
public sealed class MensajeSalida
{
    public const string PedidoCreado = "pedido.creado";
    public const string PedidoPagado = "pedido.pagado";

    private MensajeSalida() { }

    public Guid Id { get; private set; }
    public string Tipo { get; private set; } = "";
    public string Carga { get; private set; } = "";
    public DateTimeOffset CreadoUtc { get; private set; }
    public DateTimeOffset? ProcesadoUtc { get; private set; }
    public int Intentos { get; private set; }
    public DateTimeOffset? ProximoIntentoUtc { get; private set; }
    public string? Error { get; private set; }

    public static MensajeSalida Crear(string tipo, string carga, DateTimeOffset ahora) => new() { Id = Guid.NewGuid(), Tipo = tipo, Carga = carga, CreadoUtc = ahora };
}
