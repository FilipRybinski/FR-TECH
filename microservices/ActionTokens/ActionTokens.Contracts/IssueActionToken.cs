using Shared.Core.Abstractions;

namespace ActionTokens.Contracts;

/// <summary>Creates a token that lets <paramref name="SubjectId"/> perform <paramref name="Purpose"/> once (or a few times).</summary>
/// <param name="Purpose">What the token allows.</param>
/// <param name="SubjectId">Whom the token is for, e.g. the user id.</param>
/// <param name="Lifetime">How long the token is valid; null takes the purpose's default from configuration.</param>
/// <param name="MaxUses">How many times the token can be used; null means any number of times until it expires.</param>
/// <param name="RevokePrevious">Revoke the subject's earlier tokens for this purpose, so only the newest link works.</param>
/// <param name="RequestId">
/// Id of the caller's operation (e.g. the id of the message that asked for the e-mail). A retry with the same id
/// is not stopped by the cooldown: it replaces the token of the earlier attempt, whose link was never sent.
/// </param>
/// <param name="SubjectStamp">
/// The subject's account stamp at issue time; allowed only for <see cref="ActionTokenPurpose.PasswordReset"/>.
/// It is returned by check and consume, never put in a link or a queue.
/// </param>
public sealed record IssueActionToken(
    ActionTokenPurpose Purpose,
    Guid SubjectId,
    TimeSpan? Lifetime = null,
    int? MaxUses = 1,
    bool RevokePrevious = true,
    Guid? RequestId = null,
    Guid? SubjectStamp = null) : IQuery<IssuedActionToken?>;

/// <summary>A new token. <paramref name="Token"/> is shown only here: the service stores just its hash.</summary>
public sealed record IssuedActionToken(string Token, DateTime ExpiresAt, TimeSpan Lifetime);
