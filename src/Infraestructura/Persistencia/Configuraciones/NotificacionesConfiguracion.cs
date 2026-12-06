using BlackHellHeim.Dominio.Notificaciones;
using BlackHellHeim.Infraestructura.Identidad;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlackHellHeim.Infraestructura.Persistencia.Configuraciones;

public sealed class NotificacionConfiguracion : IEntityTypeConfiguration<Notificacion>
{
    public void Configure(EntityTypeBuilder<Notificacion> n)
    {
        n.ToTable("Notificaciones", "dbo");
        n.HasKey(x => x.Id);
        n.Property(x => x.Id).ValueGeneratedNever();
        n.Property(x => x.Tipo).HasMaxLength(Notificacion.MaxTipo);
        n.Property(x => x.Titulo).HasMaxLength(Notificacion.MaxTitulo);
        n.Property(x => x.Texto).HasMaxLength(Notificacion.MaxTexto);
        n.Property(x => x.PedidoId);
        n.Property(x => x.CreadaUtc);
        n.Property(x => x.LeidaUtc);
        n.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        n.HasIndex(x => new { x.PedidoId, x.Tipo }).IsUnique().HasFilter("[PedidoId] IS NOT NULL");
        n.HasIndex(x => new { x.UsuarioId, x.CreadaUtc });
        n.HasIndex(x => x.UsuarioId, "IX_Notificaciones_NoLeidas").HasFilter("[LeidaUtc] IS NULL");
    }
}

public sealed class SuscripcionPushConfiguracion : IEntityTypeConfiguration<SuscripcionPush>
{
    public void Configure(EntityTypeBuilder<SuscripcionPush> s)
    {
        s.ToTable("SuscripcionesPush", "dbo");
        s.HasKey(x => x.Id);
        s.Property(x => x.Id).ValueGeneratedNever();
        s.Property(x => x.Endpoint).HasMaxLength(SuscripcionPush.MaxEndpoint);
        s.Property(x => x.EndpointHash).HasMaxLength(64).IsFixedLength().IsUnicode(false);
        s.Property(x => x.P256dh).HasMaxLength(SuscripcionPush.MaxP256dh);
        s.Property(x => x.Auth).HasMaxLength(SuscripcionPush.MaxAuth);
        s.Property(x => x.ActualizadaUtc);
        s.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        s.HasIndex(x => x.EndpointHash).IsUnique();
        s.HasIndex(x => new { x.UsuarioId, x.ActualizadaUtc });
    }
}
