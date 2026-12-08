using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/archive/ACCOUNT-SETTINGS.md § 3a): the new address is the current one.</summary>
public sealed class EmailUnchangedException() : CustomException("The new address is the current one")
{
    public override string Code => "EMAIL_UNCHANGED";
}
