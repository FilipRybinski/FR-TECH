using Identity.Application.Security;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>
/// A browser the account trusts after the second step (D1). <c>Id</c> is the hash of the browser cookie (what the list needs to
/// remove one entry); <c>Current</c> marks the browser of this request.
/// </summary>
public sealed record TrustedBrowserDto(string Id, string Label, DateTime TrustedAt, DateTime LastUsedAt, DateTime ExpiresAt, bool Current);

/// <summary>The browsers that skip the shortened disable path (D1); empty when none is trusted.</summary>
public sealed record GetTrustedBrowsers(Guid UserId) : IQuery<IReadOnlyList<TrustedBrowserDto>>;

/// <summary>"Usuń": one trusted browser stops being trusted at once.</summary>
public sealed record RemoveTrustedBrowser(Guid UserId, string BrowserId) : ICommand;

/// <summary>"Usuń wszystkie".</summary>
public sealed record RemoveAllTrustedBrowsers(Guid UserId) : ICommand;

public sealed class GetTrustedBrowsersHandler(IKnownBrowserRepository browsers, SessionService sessions, TimeProvider time)
    : IQueryHandler<GetTrustedBrowsers, IReadOnlyList<TrustedBrowserDto>>
{
    public async Task<IReadOnlyList<TrustedBrowserDto>> HandleAsync(GetTrustedBrowsers query, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var current = sessions.CurrentBrowserHash();
        var list = await browsers.GetTrustedAsync(query.UserId, now, cancellationToken);
        return list.Select(b =>
        {
            // Whichever limit comes first: 30 days from the last use or 90 days from the grant.
            var expires = new[] { b.TrustLastUsedAt!.Value + Core.Entities.KnownBrowser.TrustIdleLifetime,
                b.TrustedAt!.Value + Core.Entities.KnownBrowser.TrustAbsoluteLifetime }.Min();
            return new TrustedBrowserDto(b.BrowserHash, b.TrustLabel ?? string.Empty, b.TrustedAt!.Value, b.TrustLastUsedAt!.Value,
                expires, b.BrowserHash == current);
        }).ToList();
    }
}

public sealed class RemoveTrustedBrowserHandler(IKnownBrowserRepository browsers, AccountActions actions, ReauthProofs proofs)
    : ICommandHandler<RemoveTrustedBrowser>
{
    public async Task HandleAsync(RemoveTrustedBrowser command, CancellationToken cancellationToken)
    {
        await proofs.RequireAsync(await actions.LoadAsync(command.UserId, cancellationToken), cancellationToken);
        if (!await browsers.RemoveTrustAsync(command.UserId, command.BrowserId, cancellationToken))
        {
            throw new TrustedBrowserNotFoundException();
        }
    }
}

public sealed class RemoveAllTrustedBrowsersHandler(IKnownBrowserRepository browsers, AccountActions actions, ReauthProofs proofs)
    : ICommandHandler<RemoveAllTrustedBrowsers>
{
    public async Task HandleAsync(RemoveAllTrustedBrowsers command, CancellationToken cancellationToken)
    {
        await proofs.RequireAsync(await actions.LoadAsync(command.UserId, cancellationToken), cancellationToken);
        await browsers.ClearTrustAsync(command.UserId, cancellationToken);
    }
}
