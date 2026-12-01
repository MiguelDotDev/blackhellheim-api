using BlackHellHeim.Dominio.Carritos;
using BlackHellHeim.Dominio.Disenos;
using BlackHellHeim.Infraestructura.Identidad;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlackHellHeim.Infraestructura.Persistencia.Configuraciones;

public sealed class CarritoConfiguracion : IEntityTypeConfiguration<Carrito>
{
    public void Configure(EntityTypeBuilder<Carrito> c)
    {
        c.ToTable("Carritos", "dbo");
        c.HasKey(x => x.Id);
        c.Property(x => x.Id).ValueGeneratedNever();
        c.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        c.HasIndex(x => x.UsuarioId).IsUnique();
        c.HasMany(x => x.Lineas).WithOne().HasForeignKey(l => l.CarritoId).OnDelete(DeleteBehavior.Cascade);
        c.Navigation(x => x.Lineas).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class LineaCarritoConfiguracion : IEntityTypeConfiguration<LineaCarrito>
{
    public void Configure(EntityTypeBuilder<LineaCarrito> c)
    {
        c.ToTable("LineasCarrito", "dbo", t => t.HasCheckConstraint("CK_LineasCarrito_Cantidad", "[Cantidad] BETWEEN 1 AND 10"));
        c.HasKey(x => x.Id);
        c.Property(x => x.Id).ValueGeneratedNever();
        c.HasOne<Diseno>().WithMany().HasForeignKey(x => x.DisenoId).OnDelete(DeleteBehavior.Restrict);
        c.HasOne<Variante>().WithMany().HasForeignKey(x => x.VarianteId).OnDelete(DeleteBehavior.Restrict);
        // La pareja (diseño, variante) debe existir en la tabla de unión de los diseños.
        c.HasOne("DisenosVariantes", (string?)null).WithMany().HasForeignKey(nameof(LineaCarrito.DisenoId), nameof(LineaCarrito.VarianteId))
            .HasPrincipalKey("DisenoId", "VarianteId").OnDelete(DeleteBehavior.Restrict);
        c.HasIndex(x => new { x.CarritoId, x.DisenoId, x.VarianteId }).IsUnique();
    }
}
