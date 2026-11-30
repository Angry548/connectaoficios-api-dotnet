using ConnectaOficios.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConnectaOficios.Domain.Data.Configurations;

public class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TokenHash).IsRequired().HasMaxLength(64).IsUnicode(false);
        builder.HasIndex(x => x.TokenHash).IsUnique();
        builder.Property(x => x.ReemplazadoPorTokenHash).HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.FechaRevocacion).IsConcurrencyToken();
        builder.HasIndex(x => x.FechaExpiracion);
        builder.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
    }
}
