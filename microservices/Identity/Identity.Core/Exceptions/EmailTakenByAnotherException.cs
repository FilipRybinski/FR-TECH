using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/ARCHITECTURE.md § 3.2): the address belongs to another account.</summary>
public sealed class EmailTakenByAnotherException() : CustomException("The address belongs to another account")
{
    public override string Code => "EMAIL_TAKEN";
}
