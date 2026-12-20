using Identity.Core.Entities;
using Identity.Core.Exceptions;

namespace Identity.Application.Security;

/// <summary>How far the confirmation of the dialog "Potwierdź, że to Ty" got.</summary>
public enum ReauthStage
{
    /// <summary>The first way (password, e-mail code, Google) is done; the account has a second step still to do.</summary>
    FirstStep = 1,

    /// <summary>Everything the account needs is confirmed: sensitive actions are allowed until <see cref="ReauthProof.ExpiresAt"/>.</summary>
    Confirmed = 2,
}

/// <summary>
/// The signed claim "this person confirmed it is them in this browser" (no table: it is a cookie only the server can make).
/// It belongs to one account, one sign-in (session) and one state of the account (stamp), so a sign-out, a password
/// change or any other change of the account's access kills it.
/// </summary>
public sealed record ReauthProof(Guid UserId, Guid? SessionId, Guid Stamp, ReauthStage Stage, DateTime ExpiresAt);

/// <summary>The cookie that carries the <see cref="ReauthProof"/> (HttpOnly, signed with Data Protection).</summary>
public interface IReauthCookie
{
    /// <summary>The proof of this request, or null when there is none or it is not genuine.</summary>
    ReauthProof? Read();

    void Set(ReauthProof proof);

    void Remove();
}

/// <summary>The answer of a confirming step: done, or the second step is what is left.</summary>
public sealed record ReauthResult(bool Confirmed, bool SecondStepRequired, DateTime? ValidUntil);

/// <summary>What the dialog needs to know to show the right way to confirm.</summary>
/// <param name="Confirmed">A full confirmation is valid now.</param>
/// <param name="ValidUntil">End of the confirmation that is valid now.</param>
/// <param name="Expired">There was a confirmation here, but it ran out (the dialog says "Minęło 10 minut").</param>
/// <param name="FirstStepDone">The first way is done, the second step is what is left.</param>
public sealed record ReauthStatus(bool Confirmed, DateTime? ValidUntil, bool Expired, bool FirstStepDone,
    bool HasPassword, bool GoogleLinked, bool TwoFactor, bool HasRecoveryCodes);

/// <summary>
/// The confirmation of a sensitive action (docs/ARCHITECTURE.md § 3.2): checks and issues the <see cref="ReauthProof"/>.
/// Wrong answers count on the same limits as signing in (the settings counter for the password and the second step, the
/// e-mail code counter for the code), so the dialog cannot be used to guess them.
/// </summary>
public class ReauthProofs(IReauthCookie cookie, IHttpContextTokenService session, TimeProvider timeProvider)
{
    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(10);

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>Lets a sensitive action through only with a full, current confirmation of this account in this sign-in.</summary>
    /// <exception cref="ReauthExpiredException">The confirmation of this browser ran out.</exception>
    /// <exception cref="ReauthRequiredException">There is none, or it no longer fits the account.</exception>
    public virtual async Task RequireAsync(_Identity user, CancellationToken cancellationToken)
    {
        switch (await ClassifyAsync(user, cancellationToken))
        {
            case Verdict.Valid:
                return;
            case Verdict.Expired:
                throw new ReauthExpiredException();
            default:
                throw new ReauthRequiredException();
        }
    }

    public async Task<ReauthStatus> StatusAsync(_Identity user, CancellationToken cancellationToken)
    {
        var verdict = await ClassifyAsync(user, cancellationToken);
        var proof = cookie.Read();
        return new ReauthStatus(verdict == Verdict.Valid, verdict == Verdict.Valid ? proof?.ExpiresAt : null,
            verdict == Verdict.Expired, verdict == Verdict.FirstStep, user.HasPassword, user.GoogleSubject is not null,
            user.IsTwoFactorEnabled, user.RecoveryCodes.Any(c => c.UsedAt is null));
    }

    /// <summary>The first way was confirmed: a full proof when the account has no second step, otherwise the half one.</summary>
    public async Task<ReauthResult> CompleteFirstStepAsync(_Identity user, CancellationToken cancellationToken)
    {
        var second = user.IsTwoFactorEnabled;
        var proof = await NewAsync(user, second ? ReauthStage.FirstStep : ReauthStage.Confirmed, cancellationToken);
        cookie.Set(proof);
        return new ReauthResult(!second, second, second ? null : proof.ExpiresAt);
    }

    /// <summary>Refuses the second step before the first one (checked before a code is counted or spent).</summary>
    /// <exception cref="ReauthFirstStepRequiredException">No first step in this browser (or it ran out).</exception>
    public async Task EnsureFirstStepAsync(_Identity user, CancellationToken cancellationToken)
    {
        if (await ClassifyAsync(user, cancellationToken) != Verdict.FirstStep)
        {
            throw new ReauthFirstStepRequiredException();
        }
    }

    /// <summary>The second step was confirmed; only after a current first step.</summary>
    /// <exception cref="ReauthFirstStepRequiredException">No first step in this browser (or it ran out).</exception>
    public async Task<ReauthResult> CompleteSecondStepAsync(_Identity user, CancellationToken cancellationToken)
    {
        await EnsureFirstStepAsync(user, cancellationToken);
        var proof = await NewAsync(user, ReauthStage.Confirmed, cancellationToken);
        cookie.Set(proof);
        return new ReauthResult(true, false, proof.ExpiresAt);
    }

    /// <summary>Forgets the confirmation (after the action it was for, or on request).</summary>
    public void Forget() => cookie.Remove();

    private async Task<ReauthProof> NewAsync(_Identity user, ReauthStage stage, CancellationToken cancellationToken) =>
        new(user.Id, (await session.ReadSessionAsync())?.SessionId, user.AccessStamp, stage, Now + Validity);

    private enum Verdict { None, Expired, FirstStep, Valid }

    private async Task<Verdict> ClassifyAsync(_Identity user, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (cookie.Read() is not { } proof || proof.UserId != user.Id || proof.Stamp != user.AccessStamp
            || proof.SessionId != (await session.ReadSessionAsync())?.SessionId)
        {
            return Verdict.None;
        }

        if (proof.ExpiresAt <= Now)
        {
            return Verdict.Expired;
        }

        if (proof.Stage == ReauthStage.FirstStep)
        {
            return Verdict.FirstStep;
        }

        // A second step switched on after the proof was made does not count as confirmed (it has no way to be).
        return Verdict.Valid;
    }
}
