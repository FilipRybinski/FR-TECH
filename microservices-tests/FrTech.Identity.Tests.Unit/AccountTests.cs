using Identity.Application.Account;
using Identity.Application.Validators;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

/// <summary>Account settings, profile tab (docs/ARCHITECTURE.md § 3.2 D-U2).</summary>
public class AccountTests
{
    private readonly FakeAccountRepository _accounts = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Get_account_returns_the_projection()
    {
        var user = _accounts.Add();

        var result = await new GetAccountHandler(_accounts).HandleAsync(new GetAccount(user.Id), default);

        Assert.Equal(user.Email, result.Email);
        Assert.False(result.Google.Linked);
    }

    [Fact]
    public async Task Get_account_of_a_missing_user_is_not_found() =>
        await Assert.ThrowsAsync<UserNotFoundException>(() =>
            new GetAccountHandler(_accounts).HandleAsync(new GetAccount(Guid.NewGuid()), default));
}
