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
        builder.HasIndex(request => request.ExpiresAt);
    }
}
