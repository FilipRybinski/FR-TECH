using Mailer.Infrastructure.Mailbox.Recipients;

namespace MyApp.Mailer.Tests.Unit;

/// <summary>Stands in for the Identity lookup of the current owner of an address.</summary>
internal sealed class FakeRecipientDirectory(Recipient? current = null) : IRecipientDirectory
{
    public Recipient? Current { get; set; } = current;

    public Exception? Failure { get; set; }

    public List<Guid> AskedFor { get; } = [];

    public Task<Recipient?> FindAsync(Guid userId, CancellationToken cancellationToken)
    {
        AskedFor.Add(userId);
        return Failure is null ? Task.FromResult(Current) : Task.FromException<Recipient?>(Failure);
    }
}

/// <summary>Stands in for Identity's code issuing: answers a fixed code (or nothing) and remembers what it was asked.</summary>
internal sealed class FakeSignInCodeIssuer(string? code = "042917", string language = "pl") : ISignInCodeIssuer
{
    public string? Code { get; set; } = code;

    public Exception? Failure { get; set; }

    public List<(Guid UserId, Guid RequestId, string Email, DateTime ExpiresAt)> Asked { get; } = [];

    public Task<IssuedSignInCode?> IssueAsync(Guid userId, Guid requestId, string email, DateTime expiresAt, CancellationToken cancellationToken)
    {
        Asked.Add((userId, requestId, email, expiresAt));
        if (Failure is not null)
        {
            return Task.FromException<IssuedSignInCode?>(Failure);
        }

        return Task.FromResult<IssuedSignInCode?>(Code is null ? null : new IssuedSignInCode(Code, language));
    }
}
