namespace Identity.Core.Dashboard;

/// <summary>One tile of the dashboard grid: a module shortcut at column <see cref="X"/>, row <see cref="Y"/> (1-based),
/// <see cref="W"/> columns wide and <see cref="H"/> rows high.</summary>
public sealed record DashboardTile(string Module, int X, int Y, int W, int H);
