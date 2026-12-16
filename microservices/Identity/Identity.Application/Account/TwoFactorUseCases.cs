using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Exceptions;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

public sealed record PasswordRequest(string Password);

public sealed record CodeRequest(string Code);

public sealed record DisableTwoFactorRequest(string Password, string Code);

public sealed record RegenerateRecoveryCodesRequest(string Password, string Code);

/// <summary>Step 1 of the wizard (D-U5): the password, then a new secret for the QR code.</summary>
public sealed record SetupTwoFactor(Guid UserId, string Password) : IQuery<TwoFactorSetupDto>;

/// <summary>Step 3: the first code from the app turns it on; the answer is the ten recovery codes (step 4).</summary>
public sealed record EnableTwoFactor(Guid UserId, string Code) : IQuery<RecoveryCodesDto>;

/// <summary>Password and a code (from the app or a recovery code).</summary>
public sealed record DisableTwoFactor(Guid UserId, string Password, string Code) : ICommand;

/// <summary>New recovery codes; the old ones stop working. Password and a code (from the app or an old recovery code), like switching off (KON-05).</summary>
public sealed record RegenerateRecoveryCodes(Guid UserId, string Password, string Code) : IQuery<RecoveryCodesDto>;

public sealed class SetupTwoFactorHandler(AccountActions actions, ISecretProtector protector, IOptions<TwoFactorConfiguration> options)
    : IQueryHandler<SetupTwoFactor, TwoFactorSetupDto>
{
    public async Task<TwoFactorSetupDto> HandleAsync(SetupTwoFactor query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        if (user.IsTwoFactorEnabled)
        {
            throw new TwoFactorAlreadyEnabledException();
        }

        await actions.EnsurePasswordAsync(user, query.Password, cancellationToken);
        var secret = Totp.NewSecret();
        user.StartTwoFactorSetup(protector.Protect(secret), actions.Now);
        await actions.SaveAsync(cancellationToken);
        return new TwoFactorSetupDto(secret, Totp.BuildUri(options.Value.Issuer, user.Email, secret));
    }
}

public sealed class EnableTwoFactorHandler(AccountActions actions, ISecretProtector protector, IOptions<TwoFactorConfiguration> options)
    : IQueryHandler<EnableTwoFactor, RecoveryCodesDto>
{
    public async Task<RecoveryCodesDto> HandleAsync(EnableTwoFactor query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        if (user.IsTwoFactorEnabled)
        {
            throw new TwoFactorAlreadyEnabledException();
        }

        var now = actions.Now;
        if (user.TwoFactorPendingSecret is not { } pending || user.TwoFactorPendingAt is not { } startedAt
            || now - startedAt > options.Value.SetupLifetime || protector.Unprotect(pending) is not { } secret)
        {
            throw new TwoFactorSetupExpiredException();
        }

        var step = await actions.VerifyCodeAsync(user, () => Totp.Verify(secret, query.Code, now, null), cancellationToken);

        var codes = RecoveryCodes.Generate();
        user.EnableTwoFactor(step, codes.Select(RecoveryCodes.Hash), now);
        await actions.NoticeAsync(user, AccountNoticeKind.TwoFactorEnabled, cancellationToken);
        await actions.SaveAsync(cancellationToken);
        return new RecoveryCodesDto(codes);
    }
}

public sealed class DisableTwoFactorHandler(AccountActions actions, TwoFactorCodes codes) : ICommandHandler<DisableTwoFactor>
{
    public async Task HandleAsync(DisableTwoFactor command, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(command.UserId, cancellationToken);
        if (!user.IsTwoFactorEnabled)
        {
            throw new TwoFactorNotEnabledException();
        }

        await actions.EnsurePasswordAsync(user, command.Password, cancellationToken);
        await actions.VerifyCodeAsync<bool>(user, () => codes.TryUse(user, command.Code, null) ? true : null, cancellationToken);

        user.DisableTwoFactor();
        await actions.NoticeAsync(user, AccountNoticeKind.TwoFactorDisabled, cancellationToken);
        await actions.SaveAndClearTrustAsync(user.Id, cancellationToken);
    }
}

public sealed class RegenerateRecoveryCodesHandler(AccountActions actions, TwoFactorCodes twoFactor) : IQueryHandler<RegenerateRecoveryCodes, RecoveryCodesDto>
{
    public async Task<RecoveryCodesDto> HandleAsync(RegenerateRecoveryCodes query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        if (!user.IsTwoFactorEnabled)
        {
            throw new TwoFactorNotEnabledException();
        }

        await actions.EnsurePasswordAsync(user, query.Password, cancellationToken);
        // Same counter as switching off; an old recovery code is spent here and replaced with the new set below.
        await actions.VerifyCodeAsync<bool>(user, () => twoFactor.TryUse(user, query.Code, null) ? true : null, cancellationToken);

        var codes = RecoveryCodes.Generate();
        user.ReplaceRecoveryCodes(codes.Select(RecoveryCodes.Hash));
        await actions.NoticeAsync(user, AccountNoticeKind.RecoveryCodesRenewed, cancellationToken);
        await actions.SaveAsync(cancellationToken);
        return new RecoveryCodesDto(codes);
    }
}
