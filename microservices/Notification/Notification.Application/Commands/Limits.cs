namespace Notification.Application.Commands;

/// <summary>Limits shared by the bulk calls of the inbox and the bell.</summary>
public static class Limits
{
    /// <summary>
    /// Most ids one bulk call hides ("Usuń wszystkie", newest first) or brings back ("Cofnij"). The delete answer then
    /// always fits into one "Cofnij" request.
    /// </summary>
    public const int MaxBulkIds = 500;
}
