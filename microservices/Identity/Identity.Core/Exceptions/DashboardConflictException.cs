using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>The dashboard was saved from another device after this one read it (stale <c>version</c>).</summary>
public sealed class DashboardConflictException() : CustomException("The dashboard was changed on another device")
{
    public override int StatusCode => 409;
    public override string Code => "DASHBOARD_CONFLICT";
}
