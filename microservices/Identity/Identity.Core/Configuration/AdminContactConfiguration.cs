namespace Identity.Core.Configuration;

/// <summary>Where a person who cannot use any way to confirm can write to the administrator ("Napisz do administratora").</summary>
public sealed class AdminContactConfiguration
{
    /// <summary>
    /// The administrator's contact e-mail address. Empty (the default) hides the link; the page then only says to contact the
    /// administrator. Never invent a value: it is set per environment.
    /// </summary>
    public string Email { get; set; } = "";
}
