using FluentValidation;
using Identity.Application.Dashboard;
using Identity.Application.Validators;
using Identity.Core.Dashboard;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

internal sealed class FakeDashboardLayoutRepository : IDashboardLayoutRepository
{
    public Dictionary<Guid, DashboardLayout> Rows { get; } = [];

    /// <summary>Simulates another device saving between the read and the write.</summary>
    public bool ConflictOnSave { get; set; }

    public Task<DashboardLayout?> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.GetValueOrDefault(userId));

    public Task<bool> SaveAsync(DashboardLayout layout, CancellationToken cancellationToken)
    {
        if (ConflictOnSave)
        {
            return Task.FromResult(false);
        }

        Rows[layout.UserId] = layout;
        return Task.FromResult(true);
    }
}

public class DashboardLayoutTests
{
    private readonly FakeDashboardLayoutRepository _repository = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly Guid _userId = Guid.NewGuid();

    private static readonly TileDto Photo = new("photo-drop", 1, 1, 2, 2);
    private static readonly TileDto Admin = new("admin", 3, 1, 1, 1);

    private SaveDashboardLayoutHandler Save => new(_repository, _time);

    [Fact]
    public async Task Nothing_saved_returns_the_empty_layout()
    {
        var result = await new GetDashboardLayoutHandler(_repository).HandleAsync(new GetDashboardLayout(_userId), default);

        Assert.Equal(0, result.Version);
        Assert.Empty(result.Desktop);
        Assert.Null(result.Mobile);
        Assert.Null(result.UpdatedAt);
    }

    [Fact]
    public async Task First_save_creates_version_1_and_each_next_save_increments_it()
    {
        var first = await Save.HandleAsync(new SaveDashboardLayout(_userId, 0, [Photo], null), default);
        var second = await Save.HandleAsync(new SaveDashboardLayout(_userId, 1, [Photo, Admin], [new("photo-drop", 1, 1, 2, 1)]), default);

        Assert.Equal(1, first.Version);
        Assert.Equal(2, second.Version);
        Assert.Equal(2, second.Desktop.Count);
        Assert.Single(second.Mobile!);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, second.UpdatedAt);
    }

    [Fact]
    public async Task Save_with_a_stale_version_is_a_conflict()
    {
        await Save.HandleAsync(new SaveDashboardLayout(_userId, 0, [Photo], null), default);

        await Assert.ThrowsAsync<DashboardConflictException>(() =>
            Save.HandleAsync(new SaveDashboardLayout(_userId, 0, [Admin], null), default));
        Assert.Equal("photo-drop", _repository.Rows[_userId].Desktop.Single().Module);
    }

    [Fact]
    public async Task First_save_with_a_version_other_than_0_is_a_conflict()
    {
        await Assert.ThrowsAsync<DashboardConflictException>(() =>
            Save.HandleAsync(new SaveDashboardLayout(_userId, 3, [Photo], null), default));
    }

    [Fact]
    public async Task A_concurrent_save_detected_by_the_database_is_a_conflict()
    {
        _repository.ConflictOnSave = true;

        var error = await Assert.ThrowsAsync<DashboardConflictException>(() =>
            Save.HandleAsync(new SaveDashboardLayout(_userId, 0, [Photo], null), default));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal("DASHBOARD_CONFLICT", error.Code);
    }

    public static TheoryData<TileDto[], string?> DesktopLayouts => new()
    {
        { [], null },
        { [new("photo-drop", 1, 1, 4, 3), new("admin", 1, 4, 1, 1)], null },
        { [new("photo-drop", 1, 1, 2, 2), new("admin", 2, 2, 1, 1)], "TILES_OVERLAP" },
        { [new("photo-drop", 1, 1, 2, 2), new("admin", 3, 2, 1, 1)], null },
        { [new("photo-drop", 1, 1, 1, 1), new("photo-drop", 2, 1, 1, 1)], "InvalidValue" },
        { [new("calendar", 1, 1, 1, 1)], "UNKNOWN_MODULE" },
        { [new("photo-drop", 4, 1, 2, 1)], "InvalidValue" },
        { [new("photo-drop", 0, 1, 1, 1)], "InvalidValue" },
        { [new("photo-drop", 1, 1, 5, 1)], "InvalidValue" },
        { [new("photo-drop", 1, 1, 1, 4)], "InvalidValue" },
        { [new("photo-drop", 1, 0, 1, 1)], "InvalidValue" },
        { [new("photo-drop", 1, 101, 1, 1)], "InvalidValue" },
        { [new("photo-drop", 1, 100, 1, 1)], null },
        { [new("photo-drop", 1, 99, 1, 3)], "InvalidValue" },
        { [new("photo-drop", 1, 98, 1, 3)], null },
        { [new("photo-drop", 1, 100, 1, 2)], "InvalidValue" },
    };

    [Theory]
    [MemberData(nameof(DesktopLayouts))]
    public void Desktop_grid_rules(TileDto[] tiles, string? expected)
    {
        Assert.Equal(expected, Validate(new SaveDashboardLayoutRequest(1, tiles, null), "Desktop"));
    }

    [Fact]
    public void Mobile_layout_has_two_columns()
    {
        Assert.Null(Validate(new SaveDashboardLayoutRequest(1, [], [new("photo-drop", 1, 1, 2, 1)]), "Mobile"));
        Assert.Equal("InvalidValue", Validate(new SaveDashboardLayoutRequest(1, [], [new("photo-drop", 2, 1, 2, 1)]), "Mobile"));
        Assert.Equal("InvalidValue", Validate(new SaveDashboardLayoutRequest(1, [], [new("photo-drop", 1, 1, 3, 1)]), "Mobile"));
    }

    [Fact]
    public void More_than_12_tiles_is_too_many()
    {
        var tiles = Enumerable.Range(1, 13).Select(i => new DashboardTile("photo-drop", 1, i, 1, 1)).ToList();
        Assert.Equal("TOO_MANY_TILES", DashboardGrid.Validate(tiles, DashboardGrid.DesktopColumns));
    }

    [Theory]
    [InlineData(int.MaxValue, 1, 2, 1)]
    [InlineData(int.MaxValue, 1, 4, 1)]
    [InlineData(1, int.MaxValue, 1, 2)]
    [InlineData(1, int.MaxValue, 1, 3)]
    [InlineData(int.MinValue, 1, 1, 1)]
    [InlineData(1, int.MinValue, 1, 1)]
    [InlineData(1, 1, int.MaxValue, 1)]
    [InlineData(1, 1, int.MinValue, 1)]
    [InlineData(1, 1, 1, int.MaxValue)]
    [InlineData(1, 1, 1, int.MinValue)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue)]
    [InlineData(int.MinValue, int.MinValue, int.MinValue, int.MinValue)]
    public void Extreme_int_values_never_overflow_into_a_valid_tile(int x, int y, int w, int h)
    {
        var tiles = new List<DashboardTile> { new("photo-drop", x, y, w, h) };
        Assert.Equal("InvalidValue", DashboardGrid.Validate(tiles, DashboardGrid.DesktopColumns));
        Assert.Equal("InvalidValue", DashboardGrid.Validate(tiles, DashboardGrid.MobileColumns));
        Assert.Equal("InvalidValue", Validate(new SaveDashboardLayoutRequest(1, [new("photo-drop", x, y, w, h)], null), "Desktop"));
    }

    [Fact]
    public void A_null_tile_is_a_validation_error_not_an_exception()
    {
        Assert.Equal("InvalidValue", Validate(new SaveDashboardLayoutRequest(1, [null!], null), "Desktop"));
        Assert.Equal("InvalidValue", Validate(new SaveDashboardLayoutRequest(1, [], [null!]), "Mobile"));
    }

    [Fact]
    public void Saving_the_layout_has_a_request_size_limit_of_16_kb()
    {
        var save = typeof(global::Identity.Api.Controllers.DashboardController)
            .GetMethod(nameof(global::Identity.Api.Controllers.DashboardController.Save))!;
        var attribute = Attribute.GetCustomAttribute(save, typeof(Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute))!;
        var bytes = attribute.GetType().GetField("_bytes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Equal(16L * 1024, bytes.GetValue(attribute));
    }

    [Fact]
    public void A_negative_version_is_rejected()
    {
        Assert.Equal("InvalidValue", Validate(new SaveDashboardLayoutRequest(-1, [], null), "Version"));
    }

    private static string? Validate(SaveDashboardLayoutRequest request, string property)
    {
        var result = new SaveDashboardLayoutRequestValidator().Validate(request);
        return result.Errors.FirstOrDefault(e => e.PropertyName == property)?.ErrorCode;
    }
}
