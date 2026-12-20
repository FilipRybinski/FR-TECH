using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class GoogleLinkRequestConfiguration : IEntityTypeConfiguration<GoogleLinkRequest>
{
    public void Configure(EntityTypeBuilder<GoogleLinkRequest> builder)
    {
        builder.ToTable("GoogleLinkRequests");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Subject).HasMaxLength(255);
        builder.Property(r => r.Email).HasMaxLength(_Identity.EmailMaxLength);
        builder.Property(r => r.SecretHash).HasMaxLength(GoogleLinkRequest.HashLength);
        builder.HasIndex(r => r.UserId);
        builder.HasIndex(r => r.ExpiresAt);

        builder.HasOne<_Identity>()
            .WithMany()
            .HasForeignKey(r => r.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
