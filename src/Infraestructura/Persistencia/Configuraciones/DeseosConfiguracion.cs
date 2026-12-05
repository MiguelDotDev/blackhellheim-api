using BlackHellHeim.Dominio.Deseos;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Infraestructura.Identidad;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlackHellHeim.Infraestructura.Persistencia.Configuraciones;

public sealed class DeseoConfiguracion : IEntityTypeConfiguration<Deseo>
{
    public void Configure(EntityTypeBuilder<Deseo> d)
    {
        d.ToTable("ListaDeseos", "dbo");
        d.HasKey(x => new { x.UsuarioId, x.DisenoId });
        d.Property(x => x.CreadoUtc);
        d.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        d.HasOne<Diseno>().WithMany().HasForeignKey(x => x.DisenoId).OnDelete(DeleteBehavior.Restrict);
        d.HasIndex(x => new { x.UsuarioId, x.CreadoUtc });
    }
}
