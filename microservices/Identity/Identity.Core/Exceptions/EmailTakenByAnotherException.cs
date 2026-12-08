using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/USTAWIENIA-KONTA.md § 3a): the address belongs to another account.</summary>
public sealed class EmailTakenByAnotherException() : CustomException("The address belongs to another account")
{
    public override string Code => "EMAIL_TAKEN";
}
