using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("UserSessions", t =>
        {
            t.HasCheckConstraint("CK_UserSessions_Method", "\"Method\" IN ('password', 'google', 'email-code')");
            t.HasCheckConstraint("CK_UserSessions_Device", "\"Device\" IN ('desktop', 'mobile', 'tablet')");
        });
        builder.HasKey(s => s.Id);
        // The id is the refresh token family, generated in code.
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Method).HasMaxLength(16)
            .HasConversion(
                v => v == SessionMethod.Google ? "google" : v == SessionMethod.EmailCode ? "email-code" : "password",
                v => v == "google" ? SessionMethod.Google : v == "email-code" ? SessionMethod.EmailCode : SessionMethod.Password);
        builder.Property(s => s.Device).HasMaxLength(16)
            .HasConversion(v => v == SessionDevice.Mobile ? "mobile" : v == SessionDevice.Tablet ? "tablet" : "desktop",
                v => v == "mobile" ? SessionDevice.Mobile : v == "tablet" ? SessionDevice.Tablet : SessionDevice.Desktop);
        builder.Property(s => s.Browser).HasMaxLength(UserSession.NameMaxLength);
        builder.Property(s => s.Os).HasMaxLength(UserSession.NameMaxLength);
        builder.Property(s => s.UserAgent).HasMaxLength(UserSession.UserAgentMaxLength);
        builder.Property(s => s.IpAddress).HasMaxLength(UserSession.IpAddressMaxLength);

        // The settings list of one user; the clean-up of ended sessions.
        builder.HasIndex(s => s.UserId);
        builder.HasIndex(s => s.EndsAt);

        builder.HasOne<_Identity>()
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // A session's refresh tokens go with it.
        builder.HasMany<RefreshToken>()
            .WithOne()
            .HasForeignKey(t => t.FamilyId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
