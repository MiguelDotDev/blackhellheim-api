using BlackHellHeim.Dominio.Pedidos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlackHellHeim.Infraestructura.Persistencia.Configuraciones;

public sealed class BorradorPedidoConfiguracion : IEntityTypeConfiguration<BorradorPedido>
{
    public void Configure(EntityTypeBuilder<BorradorPedido> c)
    {
        c.ToTable("BorradoresPedido", "dbo");
        c.HasKey(x => x.Id);
        c.Property(x => x.Id).ValueGeneratedNever();
        c.HasOne<Pedido>().WithMany().HasForeignKey(x => x.PedidoId).OnDelete(DeleteBehavior.Cascade);
        c.Property(x => x.PrintfulOrderId).HasMaxLength(60).IsUnicode(false);
        c.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12).IsUnicode(false);
        c.Property(x => x.Motivo).HasMaxLength(BorradorPedido.MaxMotivo).IsUnicode(false);
        c.HasIndex(x => x.PedidoId).IsUnique();
        c.HasIndex(x => x.PrintfulOrderId).IsUnique().HasFilter("[PrintfulOrderId] IS NOT NULL");
    }
}
