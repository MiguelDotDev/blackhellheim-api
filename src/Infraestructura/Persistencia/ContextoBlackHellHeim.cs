using BlackHellHeim.Dominio.Autenticacion;
using BlackHellHeim.Dominio.Carritos;
using BlackHellHeim.Dominio.Creadoras;
using BlackHellHeim.Dominio.Deseos;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Mockups;
using BlackHellHeim.Dominio.Notificaciones;
using BlackHellHeim.Dominio.Pagos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Dominio.Precios;
using BlackHellHeim.Dominio.Resenas;
using BlackHellHeim.Dominio.Tiendas;
using BlackHellHeim.Dominio.Webhooks;
using BlackHellHeim.Infraestructura.Identidad;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BlackHellHeim.Infraestructura.Persistencia;

/// <summary>Contexto de EF Core de BlackHellHeim. El esquema se gestiona solo con migraciones.</summary>
public class ContextoBlackHellHeim(DbContextOptions<ContextoBlackHellHeim> opciones) : IdentityDbContext<Usuario, IdentityRole<Guid>, Guid>(opciones)
{
    public DbSet<Tienda> Tiendas => Set<Tienda>();

    public DbSet<TokenRefresco> TokensRefresco => Set<TokenRefresco>();
    public DbSet<Diseno> Disenos => Set<Diseno>();
    public DbSet<ProductoBase> ProductosBase => Set<ProductoBase>();
    public DbSet<Variante> Variantes => Set<Variante>();
    public DbSet<ArchivoArte> ArchivosArte => Set<ArchivoArte>();
    public DbSet<TipoCambioDiario> TiposCambioDiarios => Set<TipoCambioDiario>();
    public DbSet<ParametrosPrecio> ParametrosPrecio => Set<ParametrosPrecio>();

    public DbSet<EventoWebhook> EventosWebhook => Set<EventoWebhook>();
    public DbSet<TareaMockup> TareasMockup => Set<TareaMockup>();
    public DbSet<ImagenMockup> ImagenesMockup => Set<ImagenMockup>();

    public DbSet<Carrito> Carritos => Set<Carrito>();
    public DbSet<LineaCarrito> LineasCarrito => Set<LineaCarrito>();

    public DbSet<Deseo> Deseos => Set<Deseo>();

    public DbSet<Resena> Resenas => Set<Resena>();

    public DbSet<Notificacion> Notificaciones => Set<Notificacion>();
    public DbSet<SuscripcionPush> SuscripcionesPush => Set<SuscripcionPush>();

    public DbSet<CodigoCreadora> CodigosCreadora => Set<CodigoCreadora>();
    public DbSet<Pedido> Pedidos => Set<Pedido>();
    public DbSet<LineaPedido> LineasPedido => Set<LineaPedido>();
    public DbSet<MensajeSalida> MensajesSalida => Set<MensajeSalida>();
    public DbSet<IntentoPago> IntentosPago => Set<IntentoPago>();
    public DbSet<BorradorPedido> BorradoresPedido => Set<BorradorPedido>();

    protected override void OnModelCreating(ModelBuilder constructor)
    {
        base.OnModelCreating(constructor);
        constructor.ApplyConfigurationsFromAssembly(typeof(ContextoBlackHellHeim).Assembly);
    }
}
