using System.Buffers.Binary;
using System.Security.Cryptography;
using Identity.Application.Security;
using Identity.Core.Entities;
using Identity.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Xunit;

namespace MyApp.Identity.Tests.Unit;

/// <summary>The real hasher inside a counter: how many password derivations one Verify costs.</summary>
internal sealed class CountingHasher(IPasswordHasher<_Identity> inner) : IPasswordHasher<_Identity>
{
    private int _verifications;

    public int Verifications => Volatile.Read(ref _verifications);

    public string HashPassword(_Identity user, string password) => inner.HashPassword(user, password);

    public PasswordVerificationResult VerifyHashedPassword(_Identity user, string hashedPassword, string providedPassword)
    {
        Interlocked.Increment(ref _verifications);
        return inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
    }
}

public class PasswordManagerCostTests
{
    private const string Password = "Synthetic-Pass-1!";

    private static string OldV2(string password) =>
        new PasswordHasher<_Identity>(Microsoft.Extensions.Options.Options.Create(
            new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2 })).HashPassword(null!, password);

    // V3, HMACSHA256, 10,000 iterations: an older ASP.NET Identity default.
    internal static string V3Sha256(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var subkey = Rfc2898DeriveBytes.Pbkdf2(password, salt, 10_000, HashAlgorithmName.SHA256, 32);
        var blob = new byte[13 + salt.Length + subkey.Length];
        blob[0] = 0x01;
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(1), 1);
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(5), 10_000);
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(9), 16);
        salt.CopyTo(blob, 13);
        subkey.CopyTo(blob, 13 + salt.Length);
        return Convert.ToBase64String(blob);
    }

    private static (PasswordManager Manager, CountingHasher Hasher) New()
    {
        var hasher = new CountingHasher(new PasswordHasher<_Identity>());
        return (new PasswordManager(hasher), hasher);
    }

    public static IEnumerable<object[]> Stored() =>
    [
        ["none", 1],
        ["current", 1],
        ["identityV2", 2],
        ["v3sha256", 2],
    ];

    private static string? Make(string kind, PasswordManager manager) => kind switch
    {
        "none" => null,
        "current" => manager.Secure(Password),
        "identityV2" => OldV2(Password),
        "v3sha256" => V3Sha256(Password),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    // Counts: the real check, plus one dummy check when the stored hash has another cost. The dummy
    // check on its own is the "one check at the current cost" of the other states.
    [Theory]
    [MemberData(nameof(Stored))]
    public void Every_state_costs_the_same_number_of_checks_for_a_right_and_a_wrong_password(string kind, int expected)
    {
        foreach (var password in new[] { Password, "wrong-" + Password })
        {
            var (manager, hasher) = New();
            var stored = Make(kind, manager);
            var before = hasher.Verifications;
            manager.Verify(password, stored);
            var count = hasher.Verifications - before;
            // An old hash is one real check at its own (older, cheaper or equal) cost plus one at the current cost.
            Assert.Equal(expected, count);
        }
    }

    [Fact]
    public void A_right_old_password_asks_for_a_rehash_and_a_wrong_one_does_not_succeed()
    {
        var (manager, _) = New();
        Assert.Equal(PasswordVerification.SuccessRehashNeeded, manager.Verify(Password, OldV2(Password)));
        Assert.Equal(PasswordVerification.SuccessRehashNeeded, manager.Verify(Password, V3Sha256(Password)));
        Assert.Equal(PasswordVerification.Failed, manager.Verify("wrong", OldV2(Password)));
        Assert.Equal(PasswordVerification.Failed, manager.Verify("wrong", V3Sha256(Password)));
        Assert.Equal(PasswordVerification.Success, manager.Verify(Password, manager.Secure(Password)));
        Assert.Equal(PasswordVerification.Failed, manager.Verify(Password, null));
    }

    [Fact]
    public void The_dummy_hash_is_created_in_the_constructor()
    {
        var hasher = new CountingHasher(new PasswordHasher<_Identity>());
        var before = hasher.Verifications;
        _ = new PasswordManager(hasher);
        Assert.Equal(0, hasher.Verifications - before);
    }
}
