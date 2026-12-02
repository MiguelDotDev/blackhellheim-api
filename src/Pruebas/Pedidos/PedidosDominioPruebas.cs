using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;
using Xunit;

namespace BlackHellHeim.Pruebas.Pedidos;

/// <summary>T009: estados, transiciones, congelación y outbox del dominio.</summary>
public class PedidosDominioPruebas
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly DomicilioPedido Domicilio = new("Ana", "5512345678", "Calle 1", "CDMX", "Ciudad de México", "06600");
    private static readonly EnvioPedido Envio = new("STANDARD", "Envío estándar", 6, 8, 258m);

    private static Pedido Nuevo() => Pedido.Crear(Guid.NewGuid(), "k1", new string('a', 64),
        [new(Guid.NewGuid(), Guid.NewGuid(), 2, 200m), new(Guid.NewGuid(), Guid.NewGuid(), 1, 300m)], Envio, Domicilio, Ahora);

    private static readonly Dictionary<string, Action<Pedido>> Acciones = new()
    {
        ["Pagar"] = p => p.MarcarPagado(Ahora),
        ["Producir"] = p => p.IniciarProduccion(Ahora),
        ["Enviar"] = p => p.Enviar(Ahora),
        ["Entregar"] = p => p.Entregar(Ahora),
        ["Cancelar"] = p => p.Cancelar(Ahora),
        ["Reembolsar"] = p => p.Reembolsar(Ahora)
    };

    private static Pedido En(EstadoPedido estado)
    {
        var p = Nuevo();
        switch (estado)
        {
            case EstadoPedido.Pagado: p.MarcarPagado(Ahora); break;
            case EstadoPedido.EnProduccion: p.MarcarPagado(Ahora); p.IniciarProduccion(Ahora); break;
            case EstadoPedido.Enviado: p.MarcarPagado(Ahora); p.IniciarProduccion(Ahora); p.Enviar(Ahora); break;
            case EstadoPedido.Entregado: p.MarcarPagado(Ahora); p.IniciarProduccion(Ahora); p.Enviar(Ahora); p.Entregar(Ahora); break;
            case EstadoPedido.Cancelado: p.Cancelar(Ahora); break;
            case EstadoPedido.Reembolsado: p.MarcarPagado(Ahora); p.Reembolsar(Ahora); break;
        }

        Assert.Equal(estado, p.Estado);
        return p;
    }

    [Fact]
    public void ElPedidoNuevoQuedaPendienteConMontosYLineasDelServidor()
    {
        var p = Nuevo();

        Assert.Equal(EstadoPedido.PendientePago, p.Estado);
        Assert.Equal(700m, p.SubtotalMxn); // 2 × 200 + 1 × 300
        Assert.Equal(258m, p.EnvioMxn);
        Assert.Equal(958m, p.TotalMxn);
        Assert.Equal(2, p.Lineas.Count);
        Assert.All(p.Lineas, l => Assert.NotEqual(Guid.Empty, l.DisenoId));
        Assert.Equal(("Ciudad de México", "06600", "STANDARD", 6, 8), (p.EstadoDomicilio, p.CodigoPostal, p.MetodoEnvioId, p.DiasEnvioMin, p.DiasEnvioMax));
        Assert.Null(p.PagadoUtc);
    }

    [Fact]
    public void UnPedidoSinLineasOConCantidadFueraDeRangoSeRechaza()
    {
        Assert.Throws<ReglaDeNegocioException>(() => Pedido.Crear(Guid.NewGuid(), "k", "h", [], Envio, Domicilio, Ahora));
        Assert.Throws<ReglaDeNegocioException>(() => Pedido.Crear(Guid.NewGuid(), "k", "h", [new(Guid.NewGuid(), Guid.NewGuid(), 11, 1m)], Envio, Domicilio, Ahora));
        Assert.Throws<ReglaDeNegocioException>(() => Pedido.Crear(Guid.NewGuid(), "k", "h", [new(Guid.NewGuid(), Guid.NewGuid(), 0, 1m)], Envio, Domicilio, Ahora));
    }

    public static IEnumerable<object[]> Matriz()
    {
        // (estado de partida, acción, estado resultante o null si se rechaza)
        var validas = new Dictionary<(EstadoPedido, string), EstadoPedido>
        {
            [(EstadoPedido.PendientePago, "Pagar")] = EstadoPedido.Pagado,
            [(EstadoPedido.PendientePago, "Cancelar")] = EstadoPedido.Cancelado,
            [(EstadoPedido.Pagado, "Producir")] = EstadoPedido.EnProduccion,
            [(EstadoPedido.Pagado, "Reembolsar")] = EstadoPedido.Reembolsado,
            [(EstadoPedido.EnProduccion, "Enviar")] = EstadoPedido.Enviado,
            [(EstadoPedido.EnProduccion, "Reembolsar")] = EstadoPedido.Reembolsado,
            [(EstadoPedido.Enviado, "Entregar")] = EstadoPedido.Entregado
        };
        foreach (var estado in Enum.GetValues<EstadoPedido>())
            foreach (var accion in new[] { "Pagar", "Producir", "Enviar", "Entregar", "Cancelar", "Reembolsar" })
                yield return [estado, accion, validas.TryGetValue((estado, accion), out var destino) ? destino : (EstadoPedido?)null!];
    }

    [Theory]
    [MemberData(nameof(Matriz))]
    public void SoloLasTransicionesDeLaTablaSonValidas(EstadoPedido origen, string accion, EstadoPedido? destino)
    {
        var p = En(origen);

        if (destino is { } esperado)
        {
            Acciones[accion](p);
            Assert.Equal(esperado, p.Estado);
        }
        else if (origen == EstadoPedido.Pagado && accion == "Pagar")
        {
            Acciones[accion](p); // idempotente: no cambia nada
            Assert.Equal(EstadoPedido.Pagado, p.Estado);
        }
        else
        {
            var e = Assert.Throws<ReglaDeNegocioException>(() => Acciones[accion](p));
            Assert.Equal("transicion_invalida", e.Codigo);
            Assert.Equal(origen, p.Estado);
        }
    }

    [Fact]
    public void PagarDosVecesEsIdempotenteYNoCambiaLaFecha()
    {
        var p = Nuevo();

        Assert.True(p.MarcarPagado(Ahora));
        Assert.False(p.MarcarPagado(Ahora.AddHours(1)));

        Assert.Equal(Ahora, p.PagadoUtc);
        Assert.Equal(EstadoPedido.Pagado, p.Estado);
    }

    [Fact]
    public void MientrasEstaPendienteSePuedeRefrescarConLosPreciosVigentes()
    {
        var p = Nuevo();
        var nuevos = p.Lineas.Select(l => new LineaNuevaPedido(l.DisenoId, l.VarianteId, l.Cantidad, l.PrecioUnitarioMxn + 10m)).ToList();

        p.Refrescar(nuevos, Envio with { CostoMxn = 300m }, Ahora.AddMinutes(5));

        Assert.Equal(730m, p.SubtotalMxn); // 2 × 210 + 1 × 310
        Assert.Equal((300m, 1030m), (p.EnvioMxn, p.TotalMxn));
        Assert.Equal(Ahora.AddMinutes(5), p.ActualizadoUtc);
    }

    [Theory]
    [InlineData(EstadoPedido.Pagado)]
    [InlineData(EstadoPedido.EnProduccion)]
    [InlineData(EstadoPedido.Enviado)]
    [InlineData(EstadoPedido.Entregado)]
    [InlineData(EstadoPedido.Cancelado)]
    [InlineData(EstadoPedido.Reembolsado)]
    public void DespuesDePagarNingunIntentoDeCambiarMontosFunciona(EstadoPedido estado)
    {
        var p = En(estado);
        var (sub, envio, total) = (p.SubtotalMxn, p.EnvioMxn, p.TotalMxn);
        var nuevos = p.Lineas.Select(l => new LineaNuevaPedido(l.DisenoId, l.VarianteId, l.Cantidad, 1m)).ToList();

        var e = Assert.Throws<ReglaDeNegocioException>(() => p.Refrescar(nuevos, Envio with { CostoMxn = 1m }, Ahora));

        Assert.Equal("pedido_congelado", e.Codigo);
        Assert.Equal((sub, envio, total), (p.SubtotalMxn, p.EnvioMxn, p.TotalMxn));
        Assert.All(p.Lineas, l => Assert.NotEqual(1m, l.PrecioUnitarioMxn));
    }

    [Fact]
    public void ElMensajeDeSalidaNaceSinProcesar()
    {
        var m = MensajeSalida.Crear(MensajeSalida.PedidoCreado, "{}", Ahora);

        Assert.Equal(("pedido.creado", "{}", 0), (m.Tipo, m.Carga, m.Intentos));
        Assert.Null(m.ProcesadoUtc);
        Assert.NotEqual(Guid.Empty, m.Id);
    }
}
