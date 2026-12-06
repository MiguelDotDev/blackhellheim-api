using BlackHellHeim.Dominio.Creadoras;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Pedidos;
using BlackHellHeim.Infraestructura.Identidad;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlackHellHeim.Infraestructura.Persistencia.Configuraciones;

public sealed class PedidoConfiguracion : IEntityTypeConfiguration<Pedido>
{
    public void Configure(EntityTypeBuilder<Pedido> c)
    {
        c.ToTable("Pedidos", "dbo", t => t.HasCheckConstraint("CK_Pedidos_Total", "[TotalMxn] = [SubtotalMxn] + [EnvioMxn]"));
        c.HasKey(x => x.Id);
        c.Property(x => x.Id).ValueGeneratedNever();
        c.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
        // El estado es también el token de concurrencia: pagar y refrescar montos no pueden pisarse (CE-003).
        c.Property(x => x.Estado).HasConversion<string>().HasMaxLength(16).IsUnicode(false).IsConcurrencyToken();
        c.Property(x => x.ClaveIdempotencia).IsRequired().HasMaxLength(64).IsUnicode(false);
        c.Property(x => x.HuellaCuerpo).IsRequired().HasColumnType("char(64)");
        c.Property(x => x.SubtotalMxn).HasColumnType("decimal(18,2)");
        c.Property(x => x.EnvioMxn).HasColumnType("decimal(18,2)");
        // También token de concurrencia (HU-29): el total no puede cambiar entre compararlo con lo cobrado y marcar pagado.
        c.Property(x => x.TotalMxn).HasColumnType("decimal(18,2)").IsConcurrencyToken();
        c.Property(x => x.MetodoEnvioId).IsRequired().HasMaxLength(60).IsUnicode(false);
        c.Property(x => x.MetodoEnvioNombre).IsRequired().HasMaxLength(100);
        c.Property(x => x.DestinatarioNombre).IsRequired().HasMaxLength(120);
        c.Property(x => x.Telefono).IsRequired().HasMaxLength(20).IsUnicode(false);
        c.Property(x => x.Calle).IsRequired().HasMaxLength(200);
        c.Property(x => x.Ciudad).IsRequired().HasMaxLength(100);
        c.Property(x => x.EstadoDomicilio).IsRequired().HasMaxLength(60);
        c.Property(x => x.CodigoPostal).IsRequired().HasColumnType("char(5)");
        c.HasIndex(x => new { x.UsuarioId, x.ClaveIdempotencia }).IsUnique();
        c.HasIndex(x => new { x.UsuarioId, x.CreadoUtc });
        c.Property(x => x.CodigoCreadora).HasMaxLength(CodigoCreadora.MaxCodigo).IsUnicode(false);
        c.HasOne<CodigoCreadora>().WithMany().HasForeignKey(x => x.CodigoCreadora).OnDelete(DeleteBehavior.Restrict);
        c.HasIndex(x => x.CodigoCreadora);
        c.HasMany(x => x.Lineas).WithOne().HasForeignKey(l => l.PedidoId).OnDelete(DeleteBehavior.Cascade);
        c.Navigation(x => x.Lineas).UsePropertyAccessMode(PropertyAccessMode.Field);
        c.HasMany(x => x.Seguimientos).WithOne().HasForeignKey(s => s.PedidoId).OnDelete(DeleteBehavior.Cascade);
        c.Navigation(x => x.Seguimientos).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class SeguimientoEnvioConfiguracion : IEntityTypeConfiguration<SeguimientoEnvio>
{
    public void Configure(EntityTypeBuilder<SeguimientoEnvio> c)
    {
        c.ToTable("SeguimientosEnvio", "dbo");
        c.HasKey(x => x.Id);
        c.Property(x => x.Id).ValueGeneratedNever(); // sin esto EF trataría un hijo nuevo con Guid ya puesto como existente
        c.Property(x => x.EnvioIdExterno).IsRequired().HasMaxLength(64).IsUnicode(false);
        c.Property(x => x.Transportista).HasMaxLength(SeguimientoEnvio.MaxTexto);
        c.Property(x => x.Numero).HasMaxLength(SeguimientoEnvio.MaxTexto);
        c.Property(x => x.UrlRastreo).HasMaxLength(SeguimientoEnvio.MaxUrl).IsUnicode(false);
        c.HasIndex(x => new { x.PedidoId, x.EnvioIdExterno }).IsUnique();
    }
}

public sealed class LineaPedidoConfiguracion : IEntityTypeConfiguration<LineaPedido>
{
    public void Configure(EntityTypeBuilder<LineaPedido> c)
    {
        c.ToTable("LineasPedido", "dbo", t => t.HasCheckConstraint("CK_LineasPedido_Cantidad", "[Cantidad] BETWEEN 1 AND 10"));
        c.HasKey(x => x.Id);
        c.Property(x => x.Id).ValueGeneratedNever();
        c.Property(x => x.PrecioUnitarioMxn).HasColumnType("decimal(18,2)");
        c.HasOne<Diseno>().WithMany().HasForeignKey(x => x.DisenoId).OnDelete(DeleteBehavior.Restrict);
        c.HasOne<Variante>().WithMany().HasForeignKey(x => x.VarianteId).OnDelete(DeleteBehavior.Restrict);
        // La pareja (diseño, variante) debe existir en la tabla de unión de los diseños, igual que en el carrito.
        c.HasOne("DisenosVariantes", (string?)null).WithMany().HasForeignKey(nameof(LineaPedido.DisenoId), nameof(LineaPedido.VarianteId))
            .HasPrincipalKey("DisenoId", "VarianteId").OnDelete(DeleteBehavior.Restrict);
        c.HasIndex(x => new { x.PedidoId, x.DisenoId, x.VarianteId }).IsUnique();
    }
}

public sealed class MensajeSalidaConfiguracion : IEntityTypeConfiguration<MensajeSalida>
{
    public void Configure(EntityTypeBuilder<MensajeSalida> c)
    {
        c.ToTable("MensajesSalida", "dbo");
        c.HasKey(x => x.Id);
        c.Property(x => x.Id).ValueGeneratedNever();
        c.Property(x => x.Tipo).IsRequired().HasMaxLength(60).IsUnicode(false);
        c.Property(x => x.Carga).IsRequired();
        c.Property(x => x.Error).HasMaxLength(500).IsUnicode(false);
        c.HasIndex(x => new { x.ProcesadoUtc, x.CreadoUtc });
    }
}
