using Identity.Application.Mapping;
using Identity.Application.Services;
using Identity.Core.DTO;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>Body of <c>POST /Identity/UpdateProfile</c> (D-U2): both names, the same rules as sign-up.</summary>
public sealed record UpdateProfileRequest(string Name, string Surname);

/// <summary>Settings of the signed-in user (<c>GET /Identity/Account</c>).</summary>
public sealed record GetAccount(Guid UserId) : IQuery<AccountDto>;

/// <summary>Changes the user's own name; returns the user as after sign-in, so the UI updates the name everywhere.</summary>
public sealed record UpdateProfile(Guid UserId, string Name, string Surname) : IQuery<IdentityDto>;

public sealed class GetAccountHandler(IAccountRepository accounts) : IQueryHandler<GetAccount, AccountDto>
{
    public async Task<AccountDto> HandleAsync(GetAccount query, CancellationToken cancellationToken) =>
        await accounts.GetAccountAsync(query.UserId, cancellationToken) ?? throw new UserNotFoundException();
}

public sealed class UpdateProfileHandler(IAccountRepository accounts, IUnitOfWork unitOfWork)
    : IQueryHandler<UpdateProfile, IdentityDto>
{
    public async Task<IdentityDto> HandleAsync(UpdateProfile command, CancellationToken cancellationToken)
    {
        var user = await accounts.GetForUpdateAsync(command.UserId, cancellationToken) ?? throw new UserNotFoundException();
        if (user.ChangeName(command.Name, command.Surname))
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return user.ToDto();
    }
}
