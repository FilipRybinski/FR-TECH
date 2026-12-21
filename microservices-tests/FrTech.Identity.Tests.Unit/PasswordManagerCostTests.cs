using System.Buffers.Binary;
using System.Security.Cryptography;
using Identity.Application.Security;
using Identity.Core.Entities;
using Identity.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Xunit;

namespace FrTech.Identity.Tests.Unit;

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
        var hasher = new CountingHasher(PasswordManager.CurrentHasher());
        return (new PasswordManager(hasher), hasher);
    }

    // The format the stored hashes have today, written out from the parameters (V3, HMACSHA256 is NOT it: HMACSHA512, 100,000
    // iterations, 16-byte salt, 32-byte key) and not made by the hasher: red if the explicit parameters of the hasher ever change.
    internal static string TodaysFormat(string password)
    {
        var salt = new byte[16];
        for (var i = 0; i < salt.Length; i++) salt[i] = (byte)(i + 1);
        var subkey = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA512, 32);
        var blob = new byte[13 + salt.Length + subkey.Length];
        blob[0] = 0x01;
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(1), 2);
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(5), 100_000);
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(9), 16);
        salt.CopyTo(blob, 13);
        subkey.CopyTo(blob, 13 + salt.Length);
        return Convert.ToBase64String(blob);
    }

    public static IEnumerable<object[]> Stored() =>
    [
        ["none"],
        ["current"],
        ["identityV2"],
        ["v3sha256"],
        ["unreadable"],
    ];

    private static string? Make(string kind, PasswordManager manager) => kind switch
    {
        "none" => null,
        "current" => manager.Secure(Password),
        "identityV2" => OldV2(Password),
        "v3sha256" => V3Sha256(Password),
        "unreadable" => "not-a-hash-%%%",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    // One derivation for every stored value and either password; only the current format with the right password succeeds. An old
    // format is checked against the dummy, so it costs the same and gets the same answer as a wrong password.
    [Theory]
    [MemberData(nameof(Stored))]
    public void Every_state_costs_one_derivation_and_only_a_current_hash_with_the_right_password_succeeds(string kind)
    {
        foreach (var password in new[] { Password, "wrong-" + Password })
        {
            var (manager, hasher) = New();
            var stored = Make(kind, manager);
            var before = hasher.Verifications;
            var result = manager.Verify(password, stored);
            Assert.Equal(1, hasher.Verifications - before);
            Assert.Equal(kind == "current" && password == Password ? PasswordVerification.Success : PasswordVerification.Failed, result);
        }
    }

    [Fact]
    public void A_hash_made_with_todays_parameters_is_accepted_with_one_derivation()
    {
        var (manager, hasher) = New();
        var stored = TodaysFormat(Password);
        Assert.Equal(PasswordVerification.Success, manager.Verify(Password, stored));
        Assert.Equal(1, hasher.Verifications);
        Assert.Equal(PasswordVerification.Failed, manager.Verify("wrong-" + Password, stored));
        // And what the service stores is that format too: a new hash is accepted as the fixed one, with the same cost description.
        var made = Convert.FromBase64String(manager.Secure(Password));
        var fixedOne = Convert.FromBase64String(stored);
        Assert.Equal(fixedOne.Length, made.Length);
        Assert.Equal(fixedOne[..13], made[..13]);
    }

    [Fact]
    public void The_dummy_hash_is_created_in_the_constructor()
    {
        var hasher = new CountingHasher(PasswordManager.CurrentHasher());
        var before = hasher.Verifications;
        _ = new PasswordManager(hasher);
        Assert.Equal(0, hasher.Verifications - before);
    }
}
