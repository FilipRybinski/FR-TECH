using Identity.Core.Dashboard;

namespace Identity.Core.Entities;

/// <summary>
/// Dashboard tiles of one user (DASHBOARD-AND-PHOTO-DROP § 2.2), 1–1 with <see cref="_Identity"/> like
/// <see cref="UserPreferences"/>. <see cref="Version"/> is the concurrency token: a save from another device that
/// read an older version is refused. <see cref="Mobile"/> null = the frontend derives the phone layout from the desktop one.
/// </summary>
public class DashboardLayout
{
    private DashboardLayout()
    {
    }

    public DashboardLayout(Guid userId, IReadOnlyList<DashboardTile> desktop, IReadOnlyList<DashboardTile>? mobile, DateTime now)
    {
        UserId = userId;
        Desktop = desktop.ToList();
        Mobile = mobile?.ToList();
        Version = 1;
        UpdatedAt = now;
    }

    public Guid UserId { get; private set; }
    public List<DashboardTile> Desktop { get; private set; } = [];
    public List<DashboardTile>? Mobile { get; private set; }
    public int Version { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public virtual _Identity User { get; private set; } = null!;

    /// <summary>Replaces both layouts and moves to the next version.</summary>
    public void Replace(IReadOnlyList<DashboardTile> desktop, IReadOnlyList<DashboardTile>? mobile, DateTime now)
    {
        Desktop = desktop.ToList();
        Mobile = mobile?.ToList();
        Version++;
        UpdatedAt = now;
    }
}
