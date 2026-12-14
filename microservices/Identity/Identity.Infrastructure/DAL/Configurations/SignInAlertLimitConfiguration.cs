using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class SignInAlertLimitConfiguration : IEntityTypeConfiguration<SignInAlertLimit>
{
    public void Configure(EntityTypeBuilder<SignInAlertLimit> builder)
    {
        builder.ToTable("SignInAlertLimits");
        builder.HasKey(l => l.UserId);

        builder.HasOne<_Identity>()
            .WithMany()
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
