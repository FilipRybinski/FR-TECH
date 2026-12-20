using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

public sealed record ReauthPasswordRequest(string? Password);

public sealed record ReauthCodeRequest(string? Code);

/// <summary>The second step: a code from the app, or a recovery code (<c>xxxx-xxxx</c>).</summary>
public sealed record ReauthTwoFactorRequest(string? Code, string? RecoveryCode);

/// <param name="ResendInSeconds">Seconds until another code may be asked for (the dialog counts it down).</param>
public sealed record ReauthCodeSentDto(int ResendInSeconds);

/// <summary>What the dialog starts with: is there a confirmation, and which ways does the account have.</summary>
public sealed record GetReauthStatus(Guid UserId) : IQuery<ReauthStatus>;

/// <summary>First way 1: the password (the settings limit counts a wrong one).</summary>
public sealed record ConfirmReauthPassword(Guid UserId, string? Password) : IQuery<ReauthResult>;

/// <summary>First way 2, step 1: mails a six-digit code to the address of the account.</summary>
public sealed record RequestReauthEmailCode(Guid UserId) : IQuery<ReauthCodeSentDto>;

/// <summary>First way 2, step 2: the code from the e-mail (the e-mail code limit counts a wrong one).</summary>
public sealed record ConfirmReauthEmailCode(Guid UserId, string? Code) : IQuery<ReauthResult>;

/// <summary>The second step of an account with two-step verification; needs a first way done in this browser.</summary>
public sealed record ConfirmReauthTwoFactor(Guid UserId, string? Code, string? RecoveryCode) : IQuery<ReauthResult>;

public sealed class GetReauthStatusHandler(AccountActions actions, ReauthProofs proofs) : IQueryHandler<GetReauthStatus, ReauthStatus>
{
    public async Task<ReauthStatus> HandleAsync(GetReauthStatus query, CancellationToken cancellationToken) =>
        await proofs.StatusAsync(await actions.LoadAsync(query.UserId, cancellationToken), cancellationToken);
}

public sealed class ConfirmReauthPasswordHandler(AccountActions actions, ReauthProofs proofs)
    : IQueryHandler<ConfirmReauthPassword, ReauthResult>
{
    public async Task<ReauthResult> HandleAsync(ConfirmReauthPassword query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        if (!user.HasPassword)
        {
            throw new ReauthMethodUnavailableException();
        }

        await actions.EnsurePasswordAsync(user, query.Password, cancellationToken);
        return await proofs.CompleteFirstStepAsync(user, cancellationToken);
    }
}

public sealed class RequestReauthEmailCodeHandler(
    AccountActions actions,
    SignInThrottle throttle,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IEmailSignInCodeRepository codes,
    ISignUpCounterRepository counters,
    IOptions<SignInCodeConfiguration> options) : IQueryHandler<RequestReauthEmailCode, ReauthCodeSentDto>
{
    public async Task<ReauthCodeSentDto> HandleAsync(RequestReauthEmailCode query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        if (!user.IsEmailConfirmed)
        {
            throw new ReauthMethodUnavailableException();
        }

        // The same counter as the sign-in code: a locked one is refused with the time left (the dialog's lock).
        await throttle.EnsureAllowedAsync(SignInCounter.EmailCode, user.Email, cancellationToken);

        var now = actions.Now;
        var cooldown = options.Value.ResendCooldown;
        if (!await counters.TryReserveCooldownAsync($"reauth:{user.Id:N}", cooldown, now, cancellationToken))
        {
            return new ReauthCodeSentDto((int)Math.Ceiling(cooldown.TotalSeconds));
        }

        var lifetime = options.Value.CodeLifetime <= SignInCodeConfiguration.MaximumCodeLifetime
            ? options.Value.CodeLifetime : SignInCodeConfiguration.MaximumCodeLifetime;
        var request = new EmailSignInCodeRequest(Guid.CreateVersion7(), user.Email, now + lifetime);
        codes.AddRequest(request);
        await publisher.PublishAsync(new SendSignInCode(request.Id, request.Email, request.ExpiresAt, Reauth: true), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new ReauthCodeSentDto((int)Math.Ceiling(cooldown.TotalSeconds));
    }
}

public sealed class ConfirmReauthEmailCodeHandler(
    AccountActions actions,
    SignInThrottle throttle,
    EmailSignInCodes codes,
    ReauthProofs proofs) : IQueryHandler<ConfirmReauthEmailCode, ReauthResult>
{
    public async Task<ReauthResult> HandleAsync(ConfirmReauthEmailCode query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        var attempt = await throttle.ReserveAsync(SignInCounter.EmailCode, user.Email, cancellationToken);
        var code = EmailSignInCodes.Normalize(query.Code);
        if (code is null || !await codes.TryUseAsync(user.Id, user.AccessStamp, code, cancellationToken))
        {
            throttle.ThrowIfLocked(attempt);
            throw new InvalidSignInCodeException();
        }

        await throttle.ReleaseAsync(attempt, clearEarlier: false, cancellationToken);
        return await proofs.CompleteFirstStepAsync(user, cancellationToken);
    }
}

public sealed class ConfirmReauthTwoFactorHandler(AccountActions actions, TwoFactorCodes twoFactor, ReauthProofs proofs)
    : IQueryHandler<ConfirmReauthTwoFactor, ReauthResult>
{
    public async Task<ReauthResult> HandleAsync(ConfirmReauthTwoFactor query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        if (!user.IsTwoFactorEnabled)
        {
            throw new TwoFactorNotEnabledException();
        }

        // Before a guess is counted or a recovery code spent.
        await proofs.EnsureFirstStepAsync(user, cancellationToken);
        await actions.VerifyCodeAsync<bool>(user, () => twoFactor.TryUse(user, query.Code, query.RecoveryCode) ? true : null,
            cancellationToken);
        await actions.SaveAsync(cancellationToken);
        return await proofs.CompleteSecondStepAsync(user, cancellationToken);
    }
}

/// <summary>First way 3: the signed-in Google account the dialog sent the person to (the same one that is connected).</summary>
public sealed record ConfirmReauthGoogle(Guid UserId, string Subject) : IQuery<ReauthResult>;

public sealed class ConfirmReauthGoogleHandler(AccountActions actions, ReauthProofs proofs)
    : IQueryHandler<ConfirmReauthGoogle, ReauthResult>
{
    public async Task<ReauthResult> HandleAsync(ConfirmReauthGoogle query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        // Another Google account than the connected one proves nothing.
        if (user.GoogleSubject is null || !string.Equals(user.GoogleSubject, query.Subject, StringComparison.Ordinal))
        {
            throw new ReauthMethodUnavailableException();
        }

        return await proofs.CompleteFirstStepAsync(user, cancellationToken);
    }
}
