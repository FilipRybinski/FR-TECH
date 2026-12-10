using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class UserDeniedModuleConfiguration : IEntityTypeConfiguration<UserDeniedModule>
{
    public void Configure(EntityTypeBuilder<UserDeniedModule> builder)
    {
        builder.ToTable("UserDeniedModules");

        // One row per user and module: the key itself stops duplicates.
        builder.HasKey(m => new { m.UserId, m.Module });
        builder.Property(m => m.Module).HasMaxLength(32);
    }
}
