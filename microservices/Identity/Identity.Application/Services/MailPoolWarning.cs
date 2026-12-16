using Microsoft.Extensions.Logging;

namespace Identity.Application.Services;

/// <summary>
/// The shared pool of sign-up and sign-in mails per day (<c>GlobalPerDay</c>) ends silently: later requests are answered the
/// same way and no mail goes out. This writes the one log warning at 80 % and the one at 100 % of the day. The counter hands
/// out each count of the day to exactly one request, so the request that gets the threshold count is the only one that
/// writes; no extra state is needed. The entry holds numbers only, never an address. The limit itself is not changed here.
/// </summary>
public static class MailPoolWarning
{
    /// <summary>Count of the day at which the 80 % warning is written; the same as <paramref name="limit"/> when that is tiny.</summary>
    public static int WarningCount(int limit) => (int)Math.Ceiling(limit * 0.8);

    /// <param name="count">What the counter returned for the request that was committed; 0 when refused or not reserved.</param>
    public static void Report(ILogger? logger, int count, int limit)
    {
        if (logger is null || limit <= 0 || count <= 0)
        {
            return;
        }

        if (count == limit)
        {
            logger.LogWarning("The shared daily mail pool is used up: {Used} of {Limit} (100%). Further requests get no mail until the next UTC day.",
                count, limit);
        }
        else if (count == WarningCount(limit))
        {
            logger.LogWarning("The shared daily mail pool is 80% used: {Used} of {Limit}.", count, limit);
        }
    }
}
