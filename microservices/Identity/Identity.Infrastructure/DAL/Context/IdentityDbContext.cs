using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Identity.Core.Entities;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Context;

internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> dbContextOptions)
    : DbContext(dbContextOptions), IDataProtectionKeyContext
{
    /// <summary>Data Protection keys: the TOTP secrets and sign-in tickets must survive a restart or a new container.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }

    public DbSet<_Identity> Identities { get; set; }
    public DbSet<Role> Roles { get; set; }
    public DbSet<UserPreferences> UserPreferences { get; set; }
    public DbSet<UserDeniedModule> UserDeniedModules { get; set; }
    public DbSet<AdminAuditEntry> AdminAuditEntries { get; set; }
    public DbSet<DashboardLayout> DashboardLayouts { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }
    public DbSet<SignInAttempt> SignInAttempts { get; set; }
    public DbSet<SignUpTicket> SignUpTickets { get; set; }
    public DbSet<SignUpCounter> SignUpCounters { get; set; }
    public DbSet<EmailSignInCode> SignInCodes { get; set; }
    public DbSet<EmailSignInCodeRequest> SignInCodeRequests { get; set; }
    public DbSet<UserSession> UserSessions { get; set; }
    public DbSet<KnownBrowser> KnownBrowsers { get; set; }
    public DbSet<SignInAlertLimit> SignInAlertLimits { get; set; }
    public DbSet<TwoFactorRecoveryCode> TwoFactorRecoveryCodes { get; set; }
    public DbSet<TwoFactorDisableRequest> TwoFactorDisableRequests { get; set; }
    public DbSet<TwoFactorDisableLink> TwoFactorDisableLinks { get; set; }
    public DbSet<GoogleLinkRequest> GoogleLinkRequests { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
        modelBuilder.HasSequence<long>("SignInReservationNumbers");

        // MassTransit transactional outbox (messages saved with the data change) and inbox (duplicate detection).
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }
}
