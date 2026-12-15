using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class EmailSignInCodeRequestConfiguration : IEntityTypeConfiguration<EmailSignInCodeRequest>
{
    public void Configure(EntityTypeBuilder<EmailSignInCodeRequest> builder)
    {
        builder.ToTable("SignInCodeRequests");
        builder.HasKey(request => request.Id);
        builder.Property(request => request.Id).ValueGeneratedNever();
        builder.Property(request => request.Email).HasMaxLength(_Identity.EmailMaxLength).IsRequired();
        builder.Property(request => request.Language).HasMaxLength(SignUpTicket.LanguageMaxLength);
        // Defaults keep a previous version of the service able to write requests during a rolling update.
        builder.Property(request => request.Admitted).HasDefaultValue(false);
        builder.Property(request => request.ForSignUp).HasDefaultValue(false);
        builder.HasIndex(request => request.ExpiresAt);
    }
}
