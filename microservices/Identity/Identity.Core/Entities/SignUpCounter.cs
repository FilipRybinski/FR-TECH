namespace Identity.Core.Entities;

/// <summary>
/// One limit of the registration flow in a fixed UTC day (keys like <c>ip:</c>, <c>address:</c>, <c>exists:</c>,
/// <c>reset:</c>, <c>global</c>). Written only with a single conditional SQL statement by the repository.
/// </summary>
public sealed class SignUpCounter
{
    public const int KeyMaxLength = 300;

    private SignUpCounter()
    {
    }

    public string Key { get; private set; } = string.Empty;
    public DateTime WindowStartedAt { get; private set; }
    public int Count { get; private set; }
}
