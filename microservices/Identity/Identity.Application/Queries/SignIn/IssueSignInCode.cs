using Identity.Application.Security;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignIn;

/// <summary>What Mailer needs to write the code e-mail; the code is shown nowhere else.</summary>
public sealed record IssuedSignInCode(string Code, string Email, string Language, DateTime ExpiresAt);

/// <summary>
/// Mailer asks for the code at the moment it sends the e-mail (internal gRPC, docs/ARCHITECTURE.md § 3.2 D-U11), so the
/// code never travels through a queue or an outbox. Null (nothing to send) when the request expired, the account is gone,
/// unconfirmed or blocked, the address is no longer the one the request was made for, or the cooldown or a send limit of
/// the account holds the request back.
/// </summary>
public sealed record IssueSignInCode(Guid UserId, Guid RequestId) : IQuery<IssuedSignInCode?>;

public sealed class IssueSignInCodeHandler(
    IAccountRepository accounts,
    IEmailSignInCodeRepository requests,
    EmailSignInCodes codes,
    TimeProvider timeProvider) : IQueryHandler<IssueSignInCode, IssuedSignInCode?>
{
    public async Task<IssuedSignInCode?> HandleAsync(IssueSignInCode query, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (await requests.GetPendingRequestAsync(query.RequestId, query.UserId, now, cancellationToken) is not { } request)
        {
            return null;
        }

        // Looked up by the address the request was made for: an account that moved to another address in the meantime
        // is not found, and neither is an address that now belongs to another account.
        if (await accounts.GetForSignInAsync(request.Email, cancellationToken) is not { } user
            || user.Id != query.UserId || user.AccessStamp != request.AccessStamp || !user.IsEmailConfirmed || user.IsBlockedAt(now))
        {
            return null;
        }

        // Stored only if the account still has the state read here (its access stamp), see EmailSignInCodes.
        return await codes.IssueAsync(user.Id, user.AccessStamp, query.RequestId, cancellationToken) is { } code
            ? new IssuedSignInCode(code, user.Email,
                PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage),
                DateTime.SpecifyKind(request.ExpiresAt, DateTimeKind.Utc))
            : null;
    }
}
