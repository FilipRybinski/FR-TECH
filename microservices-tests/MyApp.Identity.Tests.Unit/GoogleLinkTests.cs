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

namespace MyApp.Identity.Tests.Unit;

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
        var result = await GoogleSignIn().CompleteAsync(Profile, null, false, default);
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

        var result = await GoogleSignIn().CompleteAsync(Profile, null, false, default);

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
