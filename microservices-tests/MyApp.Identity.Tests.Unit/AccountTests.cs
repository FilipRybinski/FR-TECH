using Identity.Application.Account;
using Identity.Application.Validators;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Time.Testing;

namespace MyApp.Identity.Tests.Unit;

/// <summary>Account settings, profile tab (docs/archive/ACCOUNT-SETTINGS.md D-U2).</summary>
public class AccountTests
{
    private readonly FakeAccountRepository _accounts = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Update_profile_saves_trimmed_names_and_returns_the_user()
    {
        var user = _accounts.Add();

        var result = await new UpdateProfileHandler(_accounts, _unitOfWork)
            .HandleAsync(new UpdateProfile(user.Id, "  Ola ", " Nowak-Kowalska "), default);

        Assert.Equal("Ola", result.Name);
        Assert.Equal("Nowak-Kowalska", result.Surname);
        Assert.Equal("Ola", user.Name);
        Assert.Equal(1, _unitOfWork.Saves);
    }

    [Fact]
    public async Task Same_names_do_not_write()
    {
        var user = _accounts.Add();

        await new UpdateProfileHandler(_accounts, _unitOfWork).HandleAsync(new UpdateProfile(user.Id, "Anna", "Nowak"), default);

        Assert.Equal(0, _unitOfWork.Saves);
    }

    [Fact]
    public async Task Update_profile_of_a_missing_user_is_not_found() =>
        await Assert.ThrowsAsync<UserNotFoundException>(() =>
            new UpdateProfileHandler(_accounts, _unitOfWork).HandleAsync(new UpdateProfile(Guid.NewGuid(), "A", "B"), default));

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

    [Theory]
    [InlineData("Anna", "Nowak", true, null)]
    [InlineData("", "Nowak", false, "NotEmptyValidator")]
    [InlineData("   ", "Nowak", false, "NotEmptyValidator")]
    [InlineData("Anna", "", false, "NotEmptyValidator")]
    [InlineData("Ann\u0007a", "Nowak", false, ValidationCodes.InvalidCharacters)]
    [InlineData("Anna", "Now\nak", false, ValidationCodes.InvalidCharacters)]
    [InlineData("Zoë", "O'Brien-Łęcka", true, null)]
    public void Profile_validator_checks_names(string name, string surname, bool valid, string? code)
    {
        var result = new UpdateProfileRequestValidator().Validate(new UpdateProfileRequest(name, surname));

        Assert.Equal(valid, result.IsValid);
        if (code is not null)
        {
            Assert.Equal(code, Assert.Single(result.Errors).ErrorCode);
        }
    }

    [Fact]
    public void Profile_validator_limits_names_to_50_characters()
    {
        var result = new UpdateProfileRequestValidator().Validate(new UpdateProfileRequest(new string('a', 51), "Nowak"));

        Assert.Equal("MaximumLengthValidator", Assert.Single(result.Errors).ErrorCode);
    }
}
