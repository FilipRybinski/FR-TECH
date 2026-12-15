using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class SignUpTicketConfiguration : IEntityTypeConfiguration<SignUpTicket>
{
    public void Configure(EntityTypeBuilder<SignUpTicket> builder)
    {
        // No foreign key: the address has no account yet.
        builder.ToTable("SignUpTickets");
        builder.HasKey(t => t.Email);
        builder.Property(t => t.Email).HasMaxLength(_Identity.EmailMaxLength);
        builder.Property(t => t.RequestId).ValueGeneratedNever();
        builder.Property(t => t.Method).HasConversion<string>().HasMaxLength(8);
        builder.Property(t => t.Language).HasMaxLength(SignUpTicket.LanguageMaxLength);
        builder.Property(t => t.KeyProtected).HasMaxLength(SignUpTicket.KeyProtectedMaxLength);
        builder.HasIndex(t => t.SecretHash).IsUnique();
        builder.HasIndex(t => t.RequestId).IsUnique();
        builder.HasIndex(t => t.ExpiresAt);
        builder.ToTable(table => table.HasCheckConstraint("CK_SignUpTickets_Method_Material",
            "(\"Method\" = 'Code' AND \"SecretHash\" IS NULL AND (\"CodeHash\" IS NULL) = (\"KeyProtected\" IS NULL)) " +
            "OR (\"Method\" = 'Link' AND \"CodeHash\" IS NULL AND \"KeyProtected\" IS NULL)"));
    }
}
