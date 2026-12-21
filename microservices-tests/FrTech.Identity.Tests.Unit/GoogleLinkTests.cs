using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// "Ten adres ma już konto" (mockup b1-b9): a Google address that already belongs to an account is never merged by the address
/// alone. The request waits 10 minutes, once, in the browser that holds its secret, until the owner signs in afterwards.
/// </summary>
public sealed class GoogleLinkTests
{
    private static readonly GoogleProfile Profile = new("google-sub", "anna@gmail.com");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeUserRepository _users = new();
    private readonly FakeGoogleLinkRepository _links = new();
    private readonly SessionKit _kit;
    private readonly _Identity _owner;

    public GoogleLinkTests()
    {
        _kit = new SessionKit(_users, _time);
        _kit.Links.NotMeUrl = "https://fr-tech.pl/not-me";
        _owner = _users.AddUser(Profile.Email);
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(_owner, new Role("User"));
        _owner.MarkPasswordKnown();
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private GoogleAccountSignIn GoogleSignIn() => new(new LinkingGoogleAccounts(_users), _users, new FakeRoleRepository(), _links,
        new FakePasswordManager(), new FakeRequestLanguage(), Options.Create(new TermsConfiguration()), _kit.Flow, _time);

    private GetGoogleLinkHandler Getter() => new(_links, _kit.Accounts, _time);

    private ConfirmGoogleLinkHandler Confirmer() => new(_links, new LinkingGoogleAccounts(_users), _kit.Accounts, _kit.DisableRequests,
        _kit.SessionsRepository, _kit.Sessions, _kit.Publisher, _kit.UnitOfWork, _time);

    private async Task<GoogleLinkTicket> StartAsync()
    {
        var result = await GoogleSignIn().CompleteAsync(Profile, false, default);
        Assert.False(result.Success);
        return result.Link!;
    }

    private async Task SignInAsync(_Identity? user = null)
    {
        _time.Advance(TimeSpan.FromSeconds(1));
        await _kit.SignIn.HandleAsync(new SignIn((user ?? _owner).Email, "password"), default);
    }

    [Fact]
    public async Task An_existing_address_gets_a_request_and_no_session_and_nothing_linked()
    {
        var ticket = await StartAsync();

        Assert.Null(_kit.Cookies.RefreshToken);
        Assert.Null(_owner.GoogleSubject);
        var dto = await Getter().HandleAsync(new GetGoogleLink(ticket.RequestId, ticket.Secret), default);
        Assert.Equal((GoogleLinkDto.Ready, Profile.Email, true), (dto.State, dto.Email, dto.HasPassword));
    }

    [Fact]
    public async Task Without_the_secret_of_the_browser_nothing_is_revealed()
    {
        var ticket = await StartAsync();

        foreach (var (id, secret) in new (Guid?, string?)[] { (ticket.RequestId, "other"), (ticket.RequestId, null), (null, ticket.Secret), (Guid.NewGuid(), ticket.Secret) })
        {
            var dto = await Getter().HandleAsync(new GetGoogleLink(id, secret), default);
            Assert.Equal((GoogleLinkDto.Unavailable, null, null), (dto.State, dto.Email, dto.HasPassword));
        }
    }

    [Fact]
    public async Task A_request_older_than_ten_minutes_is_expired()
    {
        var ticket = await StartAsync();
        await SignInAsync();
        _time.Advance(TimeSpan.FromMinutes(11));

        Assert.Equal(GoogleLinkDto.Expired, (await Getter().HandleAsync(new GetGoogleLink(ticket.RequestId, ticket.Secret), default)).State);
        await Assert.ThrowsAsync<GoogleLinkExpiredException>(() =>
            Confirmer().HandleAsync(new ConfirmGoogleLink(_owner.Id, ticket.RequestId, ticket.Secret), default));
        Assert.Null(_owner.GoogleSubject);
    }

    [Fact]
    public async Task Signing_in_after_the_request_lets_the_owner_connect_once_and_a_mail_with_not_me_is_queued()
    {
        var ticket = await StartAsync();
        await SignInAsync();

        await Confirmer().HandleAsync(new ConfirmGoogleLink(_owner.Id, ticket.RequestId, ticket.Secret), default);

        Assert.Equal(Profile.Subject, _owner.GoogleSubject);
        var mail = Assert.Single(_kit.Publisher.Published.OfType<AccountNoticeEmail>(), m => m.Kind == AccountNoticeKind.GoogleLinked);
        Assert.Equal((_owner.Email, Profile.Email), (mail.Email, mail.Detail));
        Assert.Equal(Now, mail.Date);
        var link = Assert.Single(_kit.DisableRequests.Links, l => l.Kind == TwoFactorDisableLinkKind.NotMe);
        Assert.Equal(mail.Id, link.Id);
        Assert.Equal(GoogleLinkDto.Unavailable, (await Getter().HandleAsync(new GetGoogleLink(ticket.RequestId, ticket.Secret), default)).State);
        await Assert.ThrowsAsync<GoogleLinkUnavailableException>(() =>
            Confirmer().HandleAsync(new ConfirmGoogleLink(_owner.Id, ticket.RequestId, ticket.Secret), default));
    }

    [Fact]
    public async Task A_session_that_started_before_the_google_sign_in_proves_nothing()
    {
        await SignInAsync();
        _time.Advance(TimeSpan.FromSeconds(5));
        var ticket = await StartAsync();

        await Assert.ThrowsAsync<GoogleLinkUnavailableException>(() =>
            Confirmer().HandleAsync(new ConfirmGoogleLink(_owner.Id, ticket.RequestId, ticket.Secret), default));
        Assert.Null(_owner.GoogleSubject);
    }

    [Fact]
    public async Task Another_account_cannot_confirm_the_request_of_the_owner()
    {
        var ticket = await StartAsync();
        var other = _users.AddUser("other@example.com");
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(other, new Role("User"));
        other.MarkPasswordKnown();
        await SignInAsync(other);

        await Assert.ThrowsAsync<GoogleLinkUnavailableException>(() =>
            Confirmer().HandleAsync(new ConfirmGoogleLink(other.Id, ticket.RequestId, ticket.Secret), default));
        Assert.Null(_owner.GoogleSubject);
        Assert.Null(other.GoogleSubject);
    }

    [Fact]
    public async Task Not_now_uses_the_request_up()
    {
        var ticket = await StartAsync();
        await SignInAsync();

        await new DeclineGoogleLinkHandler(_links, _time).HandleAsync(new DeclineGoogleLink(ticket.RequestId, ticket.Secret), default);

        await Assert.ThrowsAsync<GoogleLinkUnavailableException>(() =>
            Confirmer().HandleAsync(new ConfirmGoogleLink(_owner.Id, ticket.RequestId, ticket.Secret), default));
        Assert.Null(_owner.GoogleSubject);
    }

    [Fact]
    public async Task An_account_already_connected_to_another_google_account_gets_the_plain_failure()
    {
        _owner.LinkGoogle("someone-else", "else@gmail.com", Now);

        var result = await GoogleSignIn().CompleteAsync(Profile, false, default);

        Assert.False(result.Success);
        Assert.Null(result.Link);
        Assert.Empty(_links.Requests);
    }

    [Fact]
    public async Task A_new_request_replaces_the_earlier_one_of_the_account()
    {
        var first = await StartAsync();
        var second = await StartAsync();

        Assert.Equal(GoogleLinkDto.Unavailable, (await Getter().HandleAsync(new GetGoogleLink(first.RequestId, first.Secret), default)).State);
        Assert.Equal(GoogleLinkDto.Ready, (await Getter().HandleAsync(new GetGoogleLink(second.RequestId, second.Secret), default)).State);
    }

    [Fact]
    public async Task The_not_me_link_of_the_mail_works_only_while_the_google_account_is_connected()
    {
        var ticket = await StartAsync();
        await SignInAsync();
        await Confirmer().HandleAsync(new ConfirmGoogleLink(_owner.Id, ticket.RequestId, ticket.Secret), default);
        var mail = _kit.Publisher.Published.OfType<AccountNoticeEmail>().Single(m => m.Kind == AccountNoticeKind.GoogleLinked);
        var issuer = new IssueTwoFactorDisableLinkHandler(_kit.DisableRequests, _kit.Accounts, _kit.UnitOfWork,
            Options.Create(new TwoFactorDisableConfiguration { Enabled = true }), Options.Create(_kit.Links), _time);

        var delivery = await issuer.HandleAsync(new IssueTwoFactorDisableLink(mail.Id), default);
        Assert.StartsWith("https://fr-tech.pl/not-me#token=", delivery!.Url);

        _owner.UnlinkGoogle(Now);
        Assert.Null(await issuer.HandleAsync(new IssueTwoFactorDisableLink(mail.Id), default));
    }

    // ---- "Połącz z Google" from the settings: the proof is checked at the write, and the mail D4 goes with it ----

    private static readonly GoogleProfile SettingsProfile = new("settings-sub", "filip@gmail.com");

    private LinkGoogleFromSettingsHandler Linker(IGoogleAccountRepository? googleAccounts = null) => new(
        googleAccounts ?? new LinkingGoogleAccounts(_users), _kit.Accounts, _kit.DisableRequests, _kit.SessionsRepository, _kit.Sessions,
        _kit.Proofs, _kit.Publisher, _kit.UnitOfWork, _time);

    private Task LinkFromSettingsAsync(GoogleProfile? profile = null, IGoogleAccountRepository? googleAccounts = null) =>
        Linker(googleAccounts).HandleAsync(new LinkGoogleFromSettings(_owner.Id, profile ?? SettingsProfile), default);

    /// <summary>The owner signs in and confirms "Potwierdź, że to Ty" with the password, in this browser.</summary>
    private async Task ConfirmedSessionAsync()
    {
        _kit.Cookies.SignedInUserId = _owner.Id;
        await SignInAsync();
        await new ConfirmReauthPasswordHandler(_kit.Actions, _kit.Proofs).HandleAsync(new ConfirmReauthPassword(_owner.Id, "password"), default);
    }

    private IEnumerable<AccountNoticeEmail> LinkedMails =>
        _kit.Publisher.Published.OfType<AccountNoticeEmail>().Where(m => m.Kind == AccountNoticeKind.GoogleLinked);

    private IEnumerable<TwoFactorDisableLink> NotMeLinks => _kit.DisableRequests.Links.Where(l => l.Kind == TwoFactorDisableLinkKind.NotMe);

    private void AssertNothingChanged()
    {
        Assert.Null(_owner.GoogleSubject);
        Assert.Empty(LinkedMails);
        Assert.Empty(NotMeLinks);
    }

    [Fact]
    public async Task A_valid_proof_connects_google_from_the_settings_with_one_mail_and_one_not_me_link()
    {
        await ConfirmedSessionAsync();
        var savesBefore = _kit.UnitOfWork.Saves;

        await LinkFromSettingsAsync();

        Assert.Equal(1, _kit.UnitOfWork.Saves - savesBefore);
        Assert.Equal(SettingsProfile.Subject, _owner.GoogleSubject);
        var mail = Assert.Single(LinkedMails);
        Assert.Equal((AccountNoticeKind.GoogleLinked, _owner.Email, SettingsProfile.Email, _owner.Id), (mail.Kind, mail.Email, mail.Detail, mail.UserId));
        var link = Assert.Single(NotMeLinks);
        Assert.Equal((TwoFactorDisableLinkKind.NotMe, mail.Id), (link.Kind, link.Id));
    }

    [Fact]
    public async Task A_proof_that_ran_out_between_the_start_and_the_return_refuses_and_changes_nothing()
    {
        await ConfirmedSessionAsync();
        _time.Advance(ReauthProofs.Validity + TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<ReauthExpiredException>(() => LinkFromSettingsAsync());

        AssertNothingChanged();
    }

    [Fact]
    public async Task A_proof_of_another_sign_in_refuses_and_changes_nothing()
    {
        await ConfirmedSessionAsync();
        _kit.ReauthCookie.Proof = _kit.ReauthCookie.Proof! with { SessionId = Guid.NewGuid() };

        await Assert.ThrowsAsync<ReauthRequiredException>(() => LinkFromSettingsAsync());

        AssertNothingChanged();
    }

    [Fact]
    public async Task A_change_of_the_account_state_after_the_proof_refuses_and_changes_nothing()
    {
        await ConfirmedSessionAsync();
        _owner.RenewSessions(Now);

        await Assert.ThrowsAsync<ReauthRequiredException>(() => LinkFromSettingsAsync());

        AssertNothingChanged();
    }

    [Fact]
    public async Task A_session_that_was_ended_refuses_and_changes_nothing()
    {
        await ConfirmedSessionAsync();
        await _kit.Sessions.EndAsync(default);

        await Assert.ThrowsAnyAsync<Shared.Core.Exceptions.CustomException>(() => LinkFromSettingsAsync());

        AssertNothingChanged();
    }

    [Fact]
    public async Task A_block_or_a_deactivation_after_the_start_refuses_and_changes_nothing()
    {
        await ConfirmedSessionAsync();
        _owner.Block(null, null, false, Guid.NewGuid(), Now);
        await Assert.ThrowsAsync<GoogleLinkUnavailableException>(() => LinkFromSettingsAsync());
        AssertNothingChanged();

        _owner.Unblock(Now);
        _owner.Deactivate(Now);
        await Assert.ThrowsAsync<GoogleLinkUnavailableException>(() => LinkFromSettingsAsync());
        AssertNothingChanged();
    }

    [Fact]
    public async Task Coming_back_again_with_the_same_google_account_sends_nothing_and_another_one_is_refused()
    {
        await ConfirmedSessionAsync();
        await LinkFromSettingsAsync();

        await LinkFromSettingsAsync();

        Assert.Single(LinkedMails);
        Assert.Single(NotMeLinks);
        await Assert.ThrowsAsync<GoogleLinkUnavailableException>(() => LinkFromSettingsAsync(new GoogleProfile("another-sub", "another@gmail.com")));
        Assert.Equal(SettingsProfile.Subject, _owner.GoogleSubject);
        Assert.Single(LinkedMails);
    }

    [Fact]
    public async Task A_google_account_that_belongs_to_another_account_is_refused_and_sends_nothing()
    {
        await ConfirmedSessionAsync();

        await Assert.ThrowsAsync<GoogleLinkUnavailableException>(() => LinkFromSettingsAsync(googleAccounts: new TakenGoogleAccounts()));

        AssertNothingChanged();
        Assert.Equal(1, _kit.UnitOfWork.Rollbacks);
    }

    [Fact]
    public async Task The_not_me_link_of_the_settings_mail_works_only_while_the_google_account_is_connected()
    {
        await ConfirmedSessionAsync();
        await LinkFromSettingsAsync();
        var mail = LinkedMails.Single();
        var issuer = new IssueTwoFactorDisableLinkHandler(_kit.DisableRequests, _kit.Accounts, _kit.UnitOfWork,
            Options.Create(new TwoFactorDisableConfiguration { Enabled = true }), Options.Create(_kit.Links), _time);

        Assert.StartsWith("https://fr-tech.pl/not-me#token=", (await issuer.HandleAsync(new IssueTwoFactorDisableLink(mail.Id), default))!.Url);

        _owner.UnlinkGoogle(Now);
        Assert.Null(await issuer.HandleAsync(new IssueTwoFactorDisableLink(mail.Id), default));
    }
}

internal sealed class FakeGoogleLinkRepository : IGoogleLinkRepository
{
    public List<GoogleLinkRequest> Requests { get; } = [];

    public Task AddAsync(GoogleLinkRequest request, DateTime now, CancellationToken cancellationToken)
    {
        Requests.RemoveAll(r => r.UserId == request.UserId);
        Requests.Add(request);
        return Task.CompletedTask;
    }

    public Task<GoogleLinkRequest?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Requests.FirstOrDefault(r => r.Id == id));

    public Task<bool> TryUseAsync(Guid id, DateTime now, CancellationToken cancellationToken)
    {
        var request = Requests.FirstOrDefault(r => r.Id == id);
        if (request is null || request.UsedAt is not null)
        {
            return Task.FromResult(false);
        }

        typeof(GoogleLinkRequest).GetProperty(nameof(GoogleLinkRequest.UsedAt))!.SetValue(request, now);
        return Task.FromResult(true);
    }
}

/// <summary>The Google account is already connected to another account (the unique index refuses it).</summary>
internal sealed class TakenGoogleAccounts : IGoogleAccountRepository
{
    public Task<_Identity?> FindAsync(string subject, CancellationToken cancellationToken) => Task.FromResult<_Identity?>(null);

    public Task<bool> LinkAsync(Guid userId, string subject, string email, DateTime now, CancellationToken cancellationToken) =>
        Task.FromResult(false);
}

internal sealed class LinkingGoogleAccounts(FakeUserRepository users) : IGoogleAccountRepository
{
    public Task<_Identity?> FindAsync(string subject, CancellationToken cancellationToken) =>
        Task.FromResult(users.Users.SingleOrDefault(user => !user.IsDeleted && user.GoogleSubject == subject));

    public Task<bool> LinkAsync(Guid userId, string subject, string email, DateTime now, CancellationToken cancellationToken)
    {
        users.Users.Single(user => user.Id == userId).LinkGoogle(subject, email, now);
        return Task.FromResult(true);
    }
}
