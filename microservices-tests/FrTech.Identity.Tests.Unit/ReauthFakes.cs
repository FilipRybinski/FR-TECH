using Identity.Application.Security;
using Identity.Core.Entities;

namespace FrTech.Identity.Tests.Unit;

/// <summary>The reauth cookie of a test browser: what the server set stays until the test changes it.</summary>
internal sealed class FakeReauthCookie : IReauthCookie
{
    public ReauthProof? Proof { get; set; }
    public int Sets { get; private set; }

    public ReauthProof? Read() => Proof;

    public void Set(ReauthProof proof)
    {
        Proof = proof;
        Sets++;
    }

    public void Remove() => Proof = null;
}

/// <summary>For tests of the actions themselves: the person is always confirmed (the check has its own tests).</summary>
internal sealed class AlwaysConfirmedProofs() : ReauthProofs(new FakeReauthCookie(), new FakeHttpContextTokenService(), TimeProvider.System)
{
    public override Task RequireAsync(_Identity user, CancellationToken cancellationToken) => Task.CompletedTask;
}
