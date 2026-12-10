namespace Identity.Application.Validators;

/// <summary>Codes of Identity's own validation errors (<c>errors.{field}[].code</c>), stable for the frontend.</summary>
public static class ValidationCodes
{
    public const string EmailTaken = "EMAIL_TAKEN";
    public const string PasswordNeedsDigit = "PASSWORD_NEEDS_DIGIT";
    public const string TermsNotAccepted = "TERMS_NOT_ACCEPTED";
    public const string InvalidCharacters = "INVALID_CHARACTERS";
    public const string PasswordUnchanged = "PASSWORD_UNCHANGED";
    public const string InvalidEmail = "INVALID_EMAIL";
    public const string InvalidTwoFactorCode = "INVALID_TWO_FACTOR_CODE";
    public const string ConfirmationMismatch = "CONFIRMATION_MISMATCH";
    public const string InvalidLanguage = "INVALID_LANGUAGE";
    public const string InvalidTextScale = "INVALID_TEXT_SCALE";
    public const string InvalidTheme = "INVALID_THEME";
    public const string InvalidRole = "INVALID_ROLE";
    public const string InvalidModule = "INVALID_MODULE";
    public const string InvalidAction = "INVALID_ACTION";
    public const string DateInPast = "DATE_IN_PAST";
    public const string TooManyItems = "TOO_MANY_ITEMS";
}
