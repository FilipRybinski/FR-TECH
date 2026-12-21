using Identity.Core.Modules;

namespace Identity.Core.Dashboard;

/// <summary>
/// Rules of the dashboard grid (docs/ARCHITECTURE.md § 4): desktop 4 columns, mobile 2, tiles 1–3 rows high,
/// rows 1–100 (the last row of a tile included), at most 12 tiles, each module at most once, no overlaps. Free cells are allowed.
/// </summary>
public static class DashboardGrid
{
    public const int DesktopColumns = 4;
    public const int MobileColumns = 2;
    public const int MaxHeight = 3;
    public const int MaxRow = 100;
    public const int MaxTiles = 12;

    /// <summary>Error codes of a layout, stable for the frontend.</summary>
    public static class Codes
    {
        public const string InvalidValue = "InvalidValue";
        public const string TilesOverlap = "TILES_OVERLAP";
        public const string TooManyTiles = "TOO_MANY_TILES";
        public const string UnknownModule = "UNKNOWN_MODULE";
    }

    /// <summary>The first problem of a layout for a grid of <paramref name="columns"/> columns, or null when it is valid.</summary>
    public static string? Validate(IReadOnlyList<DashboardTile> tiles, int columns)
    {
        if (tiles.Count > MaxTiles)
        {
            return Codes.TooManyTiles;
        }

        if (tiles.Any(t => t.Module is null || !ModuleKeys.IsTile(t.Module)))
        {
            return Codes.UnknownModule;
        }

        if (tiles.Select(t => t.Module).Distinct(StringComparer.Ordinal).Count() != tiles.Count)
        {
            return Codes.InvalidValue;
        }

        // Ranges first, then the edge checks as subtractions on bounded values: no int overflow is possible.
        if (tiles.Any(t => t.W < 1 || t.W > columns || t.H < 1 || t.H > MaxHeight
                           || t.X < 1 || t.X > columns - t.W + 1 || t.Y < 1 || t.Y > MaxRow - t.H + 1))
        {
            return Codes.InvalidValue;
        }

        for (var i = 0; i < tiles.Count; i++)
        {
            for (var j = i + 1; j < tiles.Count; j++)
            {
                if (Overlap(tiles[i], tiles[j]))
                {
                    return Codes.TilesOverlap;
                }
            }
        }

        return null;
    }

    private static bool Overlap(DashboardTile a, DashboardTile b) =>
        a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;
}
