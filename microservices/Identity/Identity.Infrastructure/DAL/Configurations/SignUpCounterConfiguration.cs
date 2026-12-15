using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class SignUpCounterConfiguration : IEntityTypeConfiguration<SignUpCounter>
{
    public void Configure(EntityTypeBuilder<SignUpCounter> builder)
    {
        builder.ToTable("SignUpCounters");
        builder.HasKey(c => c.Key);
        builder.Property(c => c.Key).HasMaxLength(SignUpCounter.KeyMaxLength);
        builder.HasIndex(c => c.WindowStartedAt);
    }
}
