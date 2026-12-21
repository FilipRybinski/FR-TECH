using FluentValidation;
using Identity.Application.Dashboard;
using Identity.Core.Dashboard;
using Identity.Core.DTO;
using Identity.Core.Resources;

namespace Identity.Application.Validators;

/// <summary>Grid rules of § 2.2; the error goes to the field of the layout that breaks them (<c>desktop</c> / <c>mobile</c>).</summary>
internal sealed class SaveDashboardLayoutRequestValidator : AbstractValidator<SaveDashboardLayoutRequest>
{
    public SaveDashboardLayoutRequestValidator()
    {
        RuleFor(r => r.Version).GreaterThanOrEqualTo(0).WithErrorCode(DashboardGrid.Codes.InvalidValue);
        RuleFor(r => r.Desktop).NotNull()
            .Custom((tiles, context) => Check(tiles, DashboardGrid.DesktopColumns, context));
        RuleFor(r => r.Mobile)
            .Custom((tiles, context) => Check(tiles, DashboardGrid.MobileColumns, context))
            .When(r => r.Mobile is not null);
    }

    private static void Check(IReadOnlyList<TileDto>? tiles, int columns, ValidationContext<SaveDashboardLayoutRequest> context)
    {
        if (tiles is null)
        {
            return;
        }

        if (tiles.Any(t => t is null))
        {
            context.AddFailure(new FluentValidation.Results.ValidationFailure(context.PropertyPath, IdentityMessages.InvalidTileLayout)
            {
                ErrorCode = DashboardGrid.Codes.InvalidValue,
            });
            return;
        }

        var code = DashboardGrid.Validate(tiles.Select(DashboardLayoutMapping.ToTile).ToList(), columns);
        if (code is null)
        {
            return;
        }

        var message = code switch
        {
            DashboardGrid.Codes.TilesOverlap => IdentityMessages.TilesOverlap,
            DashboardGrid.Codes.TooManyTiles => string.Format(IdentityMessages.TooManyTiles, DashboardGrid.MaxTiles),
            DashboardGrid.Codes.UnknownModule => IdentityMessages.UnknownModule,
            _ => IdentityMessages.InvalidTileLayout,
        };
        context.AddFailure(new FluentValidation.Results.ValidationFailure(context.PropertyPath, message) { ErrorCode = code });
    }
}
