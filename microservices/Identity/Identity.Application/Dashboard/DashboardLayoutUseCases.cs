using Identity.Core.Dashboard;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Dashboard;

/// <summary>Body of <c>PUT /Identity/Dashboard</c>: the version read before the change and both layouts.</summary>
/// <param name="Version">Version from the last read (0 when nothing was saved yet).</param>
/// <param name="Mobile">Null = no separate phone layout (the frontend derives it).</param>
public sealed record SaveDashboardLayoutRequest(int Version, IReadOnlyList<TileDto> Desktop, IReadOnlyList<TileDto>? Mobile);

/// <summary>Saved dashboard of a user, or the empty one.</summary>
public sealed record GetDashboardLayout(Guid UserId) : IQuery<DashboardLayoutDto>;

/// <summary>Replaces the dashboard of a user when <paramref name="Version"/> is still current (409 <c>DASHBOARD_CONFLICT</c> otherwise).</summary>
public sealed record SaveDashboardLayout(Guid UserId, int Version, IReadOnlyList<TileDto> Desktop, IReadOnlyList<TileDto>? Mobile)
    : IQuery<DashboardLayoutDto>;

public sealed class GetDashboardLayoutHandler(IDashboardLayoutRepository repository) : IQueryHandler<GetDashboardLayout, DashboardLayoutDto>
{
    public async Task<DashboardLayoutDto> HandleAsync(GetDashboardLayout query, CancellationToken cancellationToken)
    {
        var layout = await repository.GetAsync(query.UserId, cancellationToken);
        return layout?.ToDto() ?? DashboardLayoutMapping.Empty;
    }
}

public sealed class SaveDashboardLayoutHandler(IDashboardLayoutRepository repository, TimeProvider timeProvider)
    : IQueryHandler<SaveDashboardLayout, DashboardLayoutDto>
{
    public async Task<DashboardLayoutDto> HandleAsync(SaveDashboardLayout command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var desktop = command.Desktop.Select(DashboardLayoutMapping.ToTile).ToList();
        var mobile = command.Mobile?.Select(DashboardLayoutMapping.ToTile).ToList();

        var layout = await repository.GetAsync(command.UserId, cancellationToken);
        if (layout is null)
        {
            if (command.Version != 0)
            {
                throw new DashboardConflictException();
            }

            layout = new DashboardLayout(command.UserId, desktop, mobile, now);
        }
        else
        {
            if (layout.Version != command.Version)
            {
                throw new DashboardConflictException();
            }

            layout.Replace(desktop, mobile, now);
        }

        // The version check above is only a fast path: the concurrency token makes two simultaneous saves safe.
        if (!await repository.SaveAsync(layout, cancellationToken))
        {
            throw new DashboardConflictException();
        }

        return layout.ToDto();
    }
}

internal static class DashboardLayoutMapping
{
    public static readonly DashboardLayoutDto Empty = new(0, [], null, null);

    public static DashboardTile ToTile(TileDto tile) => new(tile.Module, tile.X, tile.Y, tile.W, tile.H);

    private static TileDto ToDto(DashboardTile tile) => new(tile.Module, tile.X, tile.Y, tile.W, tile.H);

    public static DashboardLayoutDto ToDto(this DashboardLayout layout) =>
        new(layout.Version, layout.Desktop.Select(ToDto).ToList(), layout.Mobile?.Select(ToDto).ToList(), layout.UpdatedAt);
}
