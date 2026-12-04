using BlackHellHeim.Dominio.Creadoras;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlackHellHeim.Infraestructura.Persistencia.Configuraciones;

public sealed class CodigoCreadoraConfiguracion : IEntityTypeConfiguration<CodigoCreadora>
{
    public void Configure(EntityTypeBuilder<CodigoCreadora> c)
    {
        c.ToTable("CodigosCreadora", "dbo", t => t.HasCheckConstraint("CK_CodigosCreadora_Codigo", "LEN([Codigo]) >= 4"));
        // El código normalizado es la clave: no se edita ni se borra.
        c.HasKey(x => x.Codigo);
        c.Property(x => x.Codigo).HasMaxLength(CodigoCreadora.MaxCodigo).IsUnicode(false);
        c.Property(x => x.NombreCreadora).IsRequired().HasMaxLength(CodigoCreadora.MaxNombre);
        c.HasIndex(x => x.CreadoUtc);
    }
}
