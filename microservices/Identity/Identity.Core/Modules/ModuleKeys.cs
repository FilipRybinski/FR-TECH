namespace Identity.Core.Modules;

/// <summary>
/// Modules of the panel. <see cref="All"/> are the keys an administrator can take away from one user
/// (<c>deniedModules</c>, docs/ARCHITECTURE.md § 6); <see cref="Tiles"/> are the modules that can be pinned to the dashboard
/// (docs/ARCHITECTURE.md § 4). Only modules that really exist are listed. A key equals the frontend's module key.
/// </summary>
public static class ModuleKeys
{
    public const string Dashboard = "dashboard";
    public const string PhotoDrop = "photo-drop";

    /// <summary>The admin panel: reached by role, so it can be pinned but not denied per user.</summary>
    public const string Admin = "admin";

    public static readonly IReadOnlyList<string> All = [Dashboard, PhotoDrop];

    public static readonly IReadOnlyList<string> Tiles = [PhotoDrop, Admin];

    public static bool IsKnown(string value) => All.Contains(value, StringComparer.Ordinal);

    public static bool IsTile(string value) => Tiles.Contains(value, StringComparer.Ordinal);
}
