namespace Identity.Core.Entities;

/// <summary>
/// One of the ten recovery codes of two-step verification (docs/archive/ACCOUNT-SETTINGS.md D-U5). Only the SHA-256 hash is
/// stored (the code is random, 40 bits, so a fast hash is enough); a used code keeps its row with <see cref="UsedAt"/>.
/// </summary>
public sealed class TwoFactorRecoveryCode
{
    public const int CodeHashLength = 64;

    private TwoFactorRecoveryCode()
    {
    }

    public TwoFactorRecoveryCode(Guid userId, string codeHash)
    {
        if (codeHash.Length != CodeHashLength)
        {
            throw new ArgumentException("The code hash must be a hex SHA-256.", nameof(codeHash));
        }

        Id = Guid.CreateVersion7();
        UserId = userId;
        CodeHash = codeHash;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string CodeHash { get; private set; } = string.Empty;
    public DateTime? UsedAt { get; private set; }

    public void MarkUsed(DateTime now) => UsedAt = now;
}
