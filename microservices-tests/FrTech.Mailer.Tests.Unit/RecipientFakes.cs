using Mailer.Infrastructure.Mailbox.Recipients;

namespace FrTech.Mailer.Tests.Unit;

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
    public IssuedRegistrationLink? RegistrationLink { get; set; }
    public List<Guid> RegistrationRequests { get; } = [];

    public Task<IssuedRegistrationLink?> IssueSignUpLinkAsync(Guid requestId, CancellationToken cancellationToken)
    {
        RegistrationRequests.Add(requestId);
        return Task.FromResult(RegistrationLink);
    }

    /// <summary>The link Identity "issues" for the message of the delayed switch-off (null = nothing); asked ids are recorded.</summary>
    public IssuedDisableLink? DisableLink { get; set; }
    public List<Guid> DisableLinkRequests { get; } = [];

    public Task<IssuedDisableLink?> IssueTwoFactorDisableLinkAsync(Guid messageId, CancellationToken cancellationToken)
    {
        DisableLinkRequests.Add(messageId);
        return Task.FromResult(DisableLink);
    }

    public string? Code { get; set; } = code;
    public string Email { get; set; } = "anna@example.com";
    public DateTime ExpiresAt { get; set; } = AccountNoticeGoldenTests.Clock.UtcDateTime.AddMinutes(10);

    public Exception? Failure { get; set; }

    public List<(Guid? UserId, Guid RequestId)> Asked { get; } = [];

    public Task<IssuedSignInCode?> IssueAsync(Guid? userId, Guid requestId, CancellationToken cancellationToken)
    {
        Asked.Add((userId, requestId));
        if (Failure is not null)
        {
            return Task.FromException<IssuedSignInCode?>(Failure);
        }

        return Task.FromResult<IssuedSignInCode?>(Code is null ? null : new IssuedSignInCode(Code, Email, language, ExpiresAt));
    }
}
