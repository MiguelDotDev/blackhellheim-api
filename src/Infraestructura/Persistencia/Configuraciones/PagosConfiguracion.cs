using BlackHellHeim.Dominio.Pagos;
using BlackHellHeim.Dominio.Pedidos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlackHellHeim.Infraestructura.Persistencia.Configuraciones;

public sealed class IntentoPagoConfiguracion : IEntityTypeConfiguration<IntentoPago>
{
    public void Configure(EntityTypeBuilder<IntentoPago> c)
    {
        c.ToTable("IntentosPago", "dbo");
        c.HasKey(x => x.Id);
        c.Property(x => x.Id).ValueGeneratedNever();
        c.HasOne<Pedido>().WithMany().HasForeignKey(x => x.PedidoId).OnDelete(DeleteBehavior.Cascade);
        c.Property(x => x.SesionStripeId).IsRequired().HasMaxLength(100).IsUnicode(false);
        c.Property(x => x.Url).IsRequired().HasMaxLength(2048).IsUnicode(false);
        // Token de concurrencia: dos eventos de la misma sesión no pueden pisarse (un «pendiente» tardío sobre un cobro).
        c.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12).IsUnicode(false).IsConcurrencyToken();
        c.Property(x => x.Metodo).HasMaxLength(30).IsUnicode(false);
        c.Property(x => x.Alerta).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        c.Property(x => x.MonedaCobrada).HasMaxLength(3).IsUnicode(false);
        c.Property(x => x.PaymentIntentId).HasMaxLength(100).IsUnicode(false);
        c.HasIndex(x => x.SesionStripeId).IsUnique();
        // Como máximo un intento vigente por pedido, garantizado en la base.
        c.HasIndex(x => x.PedidoId, "IX_IntentosPago_Vigente").IsUnique().HasFilter("[Estado] IN ('Creado','Pendiente')");
        c.HasIndex(x => new { x.PedidoId, x.Estado });
    }
}
