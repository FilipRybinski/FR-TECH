using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

public sealed class TermsChangedException() : CustomException("The terms shown to the user are out of date")
{
    public override int StatusCode => 409;
    public override string Code => "TERMS_CHANGED";
}
