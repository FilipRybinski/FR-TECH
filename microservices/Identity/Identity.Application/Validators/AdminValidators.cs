using FluentValidation;
using Identity.Application.Admin;
using Identity.Core.Dictionary;
using Identity.Core.Entities;
using Identity.Core.Modules;
using Identity.Core.Resources;

namespace Identity.Application.Validators;

internal sealed class ChangeRoleRequestValidator : AbstractValidator<ChangeRoleRequest>
{
    public ChangeRoleRequestValidator()
    {
        RuleFor(r => r.Role)
            .Must(role => UserRoleDictionary.Parse(role) is not null)
            .WithErrorCode(ValidationCodes.InvalidRole)
            .WithMessage(_ => string.Format(IdentityMessages.InvalidRole, string.Join(", ", UserRoleDictionary.All)));
    }
}

internal sealed class SetModulesRequestValidator : AbstractValidator<SetModulesRequest>
{
    public SetModulesRequestValidator()
    {
        RuleFor(r => r.DeniedModules).NotNull();
        RuleForEach(r => r.DeniedModules)
            .Must(ModuleKeys.IsKnown)
            .WithErrorCode(ValidationCodes.InvalidModule)
            .WithMessage(_ => string.Format(IdentityMessages.InvalidModule, string.Join(", ", ModuleKeys.All)));
    }
}

internal sealed class BlockUserRequestValidator : AbstractValidator<BlockUserRequest>
{
    public BlockUserRequestValidator(TimeProvider timeProvider)
    {
        Include(new BlockRules(timeProvider));
    }
}

/// <summary>Rules of a block, shared by the single and the bulk request.</summary>
internal sealed class BlockRules : AbstractValidator<BlockUserRequest>
{
    public BlockRules(TimeProvider timeProvider)
    {
        RuleFor(r => r.Until)
            .Must(until => until is null || until.Value.ToUniversalTime() > timeProvider.GetUtcNow().UtcDateTime)
            .WithErrorCode(ValidationCodes.DateInPast)
            .WithMessage(_ => IdentityMessages.DateInPast);

        RuleFor(r => r.Reason).MaximumLength(_Identity.BlockReasonMaxLength);
    }
}

internal sealed class BulkUserRequestValidator : AbstractValidator<BulkUserRequest>
{
    public BulkUserRequestValidator(TimeProvider timeProvider)
    {
        RuleFor(r => r.Action)
            .Must(action => BulkActions.All.Contains(action))
            .WithErrorCode(ValidationCodes.InvalidAction)
            .WithMessage(_ => string.Format(IdentityMessages.InvalidAction, string.Join(", ", BulkActions.All)));

        RuleFor(r => r.Ids)
            .NotEmpty()
            .Must(ids => ids.Count <= BulkUserActionHandler.MaxIds)
            .WithErrorCode(ValidationCodes.TooManyItems)
            .WithMessage(_ => string.Format(IdentityMessages.TooManyItems, BulkUserActionHandler.MaxIds));

        RuleFor(r => r.Block)
            .NotNull()
            .When(r => r.Action == BulkActions.Block);

        RuleFor(r => r.Block!)
            .SetValidator(new BlockRules(timeProvider))
            .When(r => r.Block is not null);
    }
}

internal sealed class InternalUsersRequestValidator : AbstractValidator<InternalUsersRequest>
{
    public InternalUsersRequestValidator()
    {
        RuleFor(r => r.Ids)
            .NotEmpty()
            .Must(ids => ids.Count <= GetInternalUsersHandler.MaxIds)
            .WithErrorCode(ValidationCodes.TooManyItems)
            .WithMessage(_ => string.Format(IdentityMessages.TooManyItems, GetInternalUsersHandler.MaxIds));
    }
}
