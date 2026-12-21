using Identity.Application.Queries.GetInternalUser;

namespace FrTech.Identity.Tests.Unit;

/// <summary>What other services learn about a user over internal gRPC (docs/ARCHITECTURE.md § 3.2 D-U8, § 5 D9).</summary>
public class InternalUserTests
{
    private readonly FakeUserRepository _users = new();

    private Task<global::Identity.Core.DTO.InternalUserDto?> GetAsync(Guid id) =>
        new GetInternalUserHandler(_users).HandleAsync(new GetInternalUser(id), default);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tells_whether_the_address_is_confirmed(bool confirmed)
    {
        var user = _users.AddUser(confirmed: confirmed);

        var dto = await GetAsync(user.Id);

        Assert.Equal(confirmed, dto!.EmailConfirmed);
        Assert.Equal(user.Email, dto.Email);
    }

    [Fact]
    public async Task A_deactivated_account_gets_no_notification_e_mails_in_a_single_lookup_as_in_a_batch()
    {
        var active = _users.AddUser("active@example.com");
        var deactivated = _users.AddUser("away@example.com");
        deactivated.Deactivate(DateTime.UtcNow);

        Assert.True((await GetAsync(active.Id))!.EmailNotifications);
        Assert.False((await GetAsync(deactivated.Id))!.EmailNotifications);
    }

    [Fact]
    public async Task An_unknown_user_is_null()
    {
        Assert.Null(await GetAsync(Guid.NewGuid()));
    }
}
