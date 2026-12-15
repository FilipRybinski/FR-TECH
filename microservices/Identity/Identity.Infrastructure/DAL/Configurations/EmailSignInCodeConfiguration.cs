using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class EmailSignInCodeConfiguration : IEntityTypeConfiguration<EmailSignInCode>
{
    public void Configure(EntityTypeBuilder<EmailSignInCode> builder)
    {
        builder.ToTable("SignInCodes");
        builder.HasKey(c => c.UserId);
        builder.Property(c => c.UserId).ValueGeneratedNever();
        builder.Property(c => c.CodeHash).HasMaxLength(EmailSignInCode.HashLength).IsRequired();
        builder.Property(c => c.AccessStamp).IsRequired();
        builder.Property(c => c.KeyProtected).HasMaxLength(EmailSignInCode.KeyProtectedMaxLength).IsRequired();

        // The clean-up of expired codes.
        builder.HasIndex(c => c.ExpiresAt);

        // The code goes with the account.
        builder.HasOne<_Identity>()
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
