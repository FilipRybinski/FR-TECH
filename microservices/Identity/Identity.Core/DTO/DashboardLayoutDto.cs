namespace Identity.Core.DTO;

/// <summary>A tile: module key, column and row (1-based), width and height in cells.</summary>
public sealed record TileDto(string Module, int X, int Y, int W, int H);

/// <summary>
/// Saved dashboard of the signed-in user. <c>Version</c> 0 with empty <c>Desktop</c> = nothing saved yet;
/// <c>Mobile</c> null = derive the phone layout from the desktop one; <c>UpdatedAt</c> null when nothing is saved.
/// </summary>
public sealed record DashboardLayoutDto(int Version, IReadOnlyList<TileDto> Desktop, IReadOnlyList<TileDto>? Mobile, DateTime? UpdatedAt);
