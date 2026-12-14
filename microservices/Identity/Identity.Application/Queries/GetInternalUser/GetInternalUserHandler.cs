using Identity.Core.DTO;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.GetInternalUser;

public sealed class GetInternalUserHandler(IUserIdentityRepository userIdentityRepository)
    : IQueryHandler<GetInternalUser, InternalUserDto?>
{
    public async Task<InternalUserDto?> HandleAsync(GetInternalUser query, CancellationToken cancellationToken)
    {
        // The same projection as the batch (GetUsers), so both calls tell the same about a user, including EmailConfirmed.
        var users = await userIdentityRepository.GetInternalUsersAsync([query.Id], cancellationToken);
        return users.SingleOrDefault();
    }
}
