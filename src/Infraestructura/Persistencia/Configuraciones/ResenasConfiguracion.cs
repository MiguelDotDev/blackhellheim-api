using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Dominio.Resenas;
using BlackHellHeim.Infraestructura.Identidad;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlackHellHeim.Infraestructura.Persistencia.Configuraciones;

public sealed class ResenaConfiguracion : IEntityTypeConfiguration<Resena>
{
    public void Configure(EntityTypeBuilder<Resena> r)
    {
        r.ToTable("Resenas", "dbo", t => t.HasCheckConstraint("CK_Resenas_Estrellas", "[Estrellas] BETWEEN 1 AND 5"));
        r.HasKey(x => x.Id);
        r.Property(x => x.Id).ValueGeneratedNever();
        r.Property(x => x.Estrellas);
        r.Property(x => x.Comentario).HasMaxLength(Resena.MaxComentario);
        r.Property(x => x.Alias).HasMaxLength(Resena.MaxAlias);
        r.Property(x => x.Oculta);
        r.Property(x => x.CreadaUtc);
        r.Property(x => x.ActualizadaUtc);
        r.Property(x => x.EliminadaUtc);
        r.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        r.HasOne<Diseno>().WithMany().HasForeignKey(x => x.DisenoId).OnDelete(DeleteBehavior.Restrict);
        r.HasIndex(x => new { x.UsuarioId, x.DisenoId }).IsUnique();
        r.HasIndex(x => new { x.DisenoId, x.CreadaUtc });
    }
}
