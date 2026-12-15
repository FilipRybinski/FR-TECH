using Identity.Application.Mapping;
using Identity.Application.Services;
using Identity.Core.DTO;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>Settings of the signed-in user (<c>GET /Identity/Account</c>).</summary>
public sealed record GetAccount(Guid UserId) : IQuery<AccountDto>;

public sealed class GetAccountHandler(IAccountRepository accounts) : IQueryHandler<GetAccount, AccountDto>
{
    public async Task<AccountDto> HandleAsync(GetAccount query, CancellationToken cancellationToken) =>
        await accounts.GetAccountAsync(query.UserId, cancellationToken) ?? throw new UserNotFoundException();
}
