using Identity.Contracts;
using FluentValidation;
using Identity.Application.Admin;
using Identity.Application.Handlers.IsAuthorized;
using Identity.Application.Messages;
using Identity.Application.Queries.SignIn;
using Identity.Application.Validators;
using Identity.Core.Configuration;
using Identity.Core.Dictionary;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shared.Core.Access;

namespace FrTech.Identity.Tests.Unit;

public class AdminTests
{
    private readonly FakeAdminUserRepository _repository = new();
    private readonly FakeMessagePublisher _publisher = new();
    private readonly FakeRefreshTokenRepository _refreshTokens = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly _Identity _admin;

    public AdminTests()
    {
        _admin = _repository.Add("admin@example.com", administrator: true);
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private readonly FakeEmailSignInCodeRepository _codes = new(_ => null);
    private FakeUserSessionRepository? _sessionRepository;
    private FakeUserSessionRepository Sessions => _sessionRepository ??= new FakeUserSessionRepository(_refreshTokens);

    private ConfirmUserEmailHandler ConfirmHandler(AdminUserChanges changes) =>
        new(changes, new FakeUnitOfWork(), new FakePasswordManager(), Sessions, _codes);

    private AdminUserChanges Changes => new(_repository, _publisher, _time, Options.Create(new AdministrationConfiguration()));

    private T Published<T>() => _publisher.Published.OfType<T>().Single();

    // --- role ---

    [Fact]
    public async Task Administrator_cannot_change_their_own_role()
    {
        await Assert.ThrowsAsync<CannotModifyYourselfException>(() =>
            new ChangeUserRoleHandler(Changes, _repository).HandleAsync(new ChangeUserRole(_admin.Id, _admin.Id, "User"), default));
    }

    [Fact]
    public async Task The_last_active_administrator_cannot_be_demoted()
    {
        var other = _repository.Add("second@example.com", administrator: true);
        _admin.Block(null, null, false, other.Id, Now);   // the only other administrator cannot act

        await Assert.ThrowsAsync<LastAdministratorException>(() =>
            new ChangeUserRoleHandler(Changes, _repository).HandleAsync(new ChangeUserRole(_admin.Id, other.Id, "User"), default));
        Assert.Equal(UserRoleDictionary.Administrator, other.Role.Name);
        Assert.Equal(0, _repository.Saves);
    }

    [Fact]
    public async Task Promoting_a_user_renews_the_stamp_writes_the_audit_and_tells_services_and_the_user()
    {
        var user = _repository.Add("anna@example.com");
        var oldStamp = user.AccessStamp;

        var result = await new ChangeUserRoleHandler(Changes, _repository)
            .HandleAsync(new ChangeUserRole(_admin.Id, user.Id, "administrator"), default);

        Assert.Equal("Administrator", result.Role);
        Assert.NotEqual(oldStamp, user.AccessStamp);
        var audit = Assert.Single(_repository.Audit);
        Assert.Equal((AuditActions.RoleChanged, _admin.Id), (audit.Action, audit.ActorId));
        Assert.Contains("\"from\":\"User\"", audit.DetailsJson);
        Assert.Equal(user.AccessStamp, Published<UserAccessChanged>().AccessStamp);
        Assert.Equal((AccountNoticeKind.RoleChanged, "Administrator"), (Published<AccountNoticeEmail>().Kind, Published<AccountNoticeEmail>().Role));
    }

    [Fact]
    public async Task Setting_the_same_role_changes_nothing()
    {
        var user = _repository.Add("anna@example.com");

        await new ChangeUserRoleHandler(Changes, _repository).HandleAsync(new ChangeUserRole(_admin.Id, user.Id, "User"), default);

        Assert.Empty(_publisher.Published);
        Assert.Empty(_repository.Audit);
    }

    // --- modules ---

    [Fact]
    public async Task Denying_a_module_is_saved_once_and_repeating_it_is_a_no_op()
    {
        var user = _repository.Add("anna@example.com");
        var handler = new SetUserModulesHandler(Changes);

        var result = await handler.HandleAsync(new SetUserModules(_admin.Id, user.Id, ["dashboard", "dashboard"]), default);
        await handler.HandleAsync(new SetUserModules(_admin.Id, user.Id, ["dashboard"]), default);

        Assert.Equal(["dashboard"], result.DeniedModules);
        Assert.Single(_repository.Audit);
        Assert.Single(_publisher.Published.OfType<UserAccessChanged>());
    }

    // --- block ---

    [Fact]
    public async Task Administrator_cannot_block_themselves()
    {
        await Assert.ThrowsAsync<CannotModifyYourselfException>(() =>
            new BlockUserHandler(Changes, _refreshTokens, new FakeUnitOfWork()).HandleAsync(new BlockUser(_admin.Id, _admin.Id, null, null, false), default));
    }

    [Fact]
    public async Task Blocking_sends_the_reason_only_when_it_may_be_shown()
    {
        var hidden = _repository.Add("hidden@example.com");
        var shown = _repository.Add("shown@example.com");
        var until = Now.AddDays(7);

        await new BlockUserHandler(Changes, _refreshTokens, new FakeUnitOfWork()).HandleAsync(new BlockUser(_admin.Id, hidden.Id, until, "spam", false), default);
        await new BlockUserHandler(Changes, _refreshTokens, new FakeUnitOfWork()).HandleAsync(new BlockUser(_admin.Id, shown.Id, until, " spam ", true), default);

        var notices = _publisher.Published.OfType<AccountNoticeEmail>().ToList();
        Assert.Equal([null, "spam"], notices.Select(n => n.Reason));
        Assert.All(notices, n => Assert.Equal((AccountNoticeKind.Blocked, until), (n.Kind, n.BlockedUntil)));
        Assert.True(hidden.IsBlockedAt(Now));
    }

    [Fact]
    public void A_block_ends_by_itself_when_its_time_has_passed()
    {
        var user = _repository.Add("anna@example.com");
        user.Block(Now.AddHours(1), null, false, _admin.Id, Now);

        Assert.True(user.IsBlockedAt(Now.AddMinutes(59)));
        Assert.False(user.IsBlockedAt(Now.AddHours(1)));
    }

    [Fact]
    public void A_block_cannot_end_in_the_past()
    {
        var user = _repository.Add("anna@example.com");
        Assert.Throws<ArgumentException>(() => user.Block(Now, null, false, _admin.Id, Now));
    }

    [Fact]
    public async Task Unblocking_an_expired_block_sends_no_email()
    {
        var user = _repository.Add("anna@example.com");
        user.Block(Now.AddMinutes(1), null, false, _admin.Id, Now);
        _time.Advance(TimeSpan.FromMinutes(2));

        await new UnblockUserHandler(Changes).HandleAsync(new UnblockUser(_admin.Id, user.Id), default);

        Assert.Null(user.BlockedAt);
        Assert.Empty(_publisher.Published.OfType<AccountNoticeEmail>());
        Assert.Single(_publisher.Published.OfType<UserAccessChanged>());
    }

    [Fact]
    public async Task Blocking_closes_the_users_shared_pages_and_unblocking_opens_them()
    {
        var user = _repository.Add("anna@example.com");

        await new BlockUserHandler(Changes, _refreshTokens, new FakeUnitOfWork()).HandleAsync(new BlockUser(_admin.Id, user.Id, null, null, false), default);
        Assert.True(Published<UserAccountSuspended>().Suspended);

        _publisher.Published.Clear();
        await new UnblockUserHandler(Changes).HandleAsync(new UnblockUser(_admin.Id, user.Id), default);
        var resumed = Published<UserAccountSuspended>();
        Assert.Equal((user.Id, false), (resumed.UserId, resumed.Suspended));
    }

    [Fact]
    public async Task Unblocking_does_not_resume_an_account_that_is_also_deactivated()
    {
        var user = _repository.Add("anna@example.com");
        user.Deactivate(Now);
        user.Block(null, null, false, _admin.Id, Now);

        await new UnblockUserHandler(Changes).HandleAsync(new UnblockUser(_admin.Id, user.Id), default);

        Assert.Null(user.BlockedAt);
        Assert.Empty(_publisher.Published.OfType<UserAccountSuspended>());
    }

    [Fact]
    public async Task A_block_that_ran_out_is_lifted_once_and_the_account_resumes()
    {
        var user = _repository.Add("anna@example.com");
        var still = _repository.Add("ewa@example.com");
        var forever = _repository.Add("jan@example.com");
        user.Block(Now.AddMinutes(5), null, false, _admin.Id, Now);
        still.Block(Now.AddHours(2), null, false, _admin.Id, Now);
        forever.Block(null, null, false, _admin.Id, Now);
        _time.Advance(TimeSpan.FromMinutes(6));
        var lifter = new ExpiredBlocksLifter(Changes, _repository, new FakeUnitOfWork());

        Assert.Equal(1, await lifter.LiftAsync(default));
        Assert.Equal(0, await lifter.LiftAsync(default));

        Assert.Null(user.BlockedAt);
        Assert.NotNull(still.BlockedAt);
        Assert.NotNull(forever.BlockedAt);
        var resumed = Published<UserAccountSuspended>();
        Assert.Equal((user.Id, false), (resumed.UserId, resumed.Suspended));
        Assert.Empty(_publisher.Published.OfType<AccountNoticeEmail>());
        var entry = Assert.Single(_repository.Audit);
        Assert.Equal((user.Id, AuditActions.BlockExpired, (Guid?)null), (entry.TargetUserId, entry.Action, entry.ActorId));
    }

    [Fact]
    public async Task A_block_that_ran_out_does_not_resume_a_deactivated_account()
    {
        var user = _repository.Add("anna@example.com");
        user.Deactivate(Now);
        user.Block(Now.AddMinutes(5), null, false, _admin.Id, Now);
        _time.Advance(TimeSpan.FromMinutes(6));

        await new ExpiredBlocksLifter(Changes, _repository, new FakeUnitOfWork()).LiftAsync(default);

        Assert.Null(user.BlockedAt);
        Assert.Empty(_publisher.Published.OfType<UserAccountSuspended>());
    }

    // --- delete and restore ---

    [Fact]
    public async Task Deleting_is_soft_idempotent_and_restorable()
    {
        var user = _repository.Add("anna@example.com");
        var handler = new DeleteUserHandler(Changes, _refreshTokens, new FakeUnitOfWork());

        await handler.HandleAsync(new DeleteUser(_admin.Id, user.Id), default);
        await handler.HandleAsync(new DeleteUser(_admin.Id, user.Id), default);

        Assert.True(user.IsDeleted);
        Assert.Single(_repository.Audit, e => e.Action == AuditActions.Deleted);
        await Assert.ThrowsAsync<UserDeletedException>(() =>
            new BlockUserHandler(Changes, _refreshTokens, new FakeUnitOfWork()).HandleAsync(new BlockUser(_admin.Id, user.Id, null, null, false), default));

        var restored = await new RestoreUserHandler(Changes).HandleAsync(new RestoreUser(_admin.Id, user.Id), default);
        Assert.Equal("active", restored.Status);
    }

    [Fact]
    public async Task The_last_administrator_cannot_be_deleted_by_another_inactive_one()
    {
        var other = _repository.Add("second@example.com", administrator: true);
        _admin.Block(null, null, false, other.Id, Now);

        await Assert.ThrowsAsync<LastAdministratorException>(() =>
            new DeleteUserHandler(Changes, _refreshTokens, new FakeUnitOfWork()).HandleAsync(new DeleteUser(_admin.Id, other.Id), default));
    }

    // --- e-mail confirmation ---

    [Fact]
    public async Task Confirming_by_hand_is_audited_once()
    {
        var user = _repository.Add("anna@example.com", confirmed: false);
        var handler = ConfirmHandler(Changes);

        await handler.HandleAsync(new ConfirmUserEmail(_admin.Id, user.Id), default);
        await handler.HandleAsync(new ConfirmUserEmail(_admin.Id, user.Id), default);

        Assert.True(user.IsEmailConfirmed);
        Assert.Single(_repository.Audit, e => e.Action == AuditActions.EmailConfirmedByAdmin);
    }

    /// <summary>The person who typed the address never proved the mailbox: the password they chose must stop working.</summary>
    [Fact]
    public async Task Confirming_by_hand_replaces_the_password_renews_the_stamp_and_ends_sessions_and_codes()
    {
        var user = _repository.Add("anna@example.com", confirmed: false);
        var before = (user.Password, user.AccessStamp);
        await _refreshTokens.AddAsync(new RefreshToken(user.Id, Guid.NewGuid(), new string('c', 64), false, Now, Now.AddDays(1),
            Now.AddDays(90)), default);

        await ConfirmHandler(Changes).HandleAsync(new ConfirmUserEmail(_admin.Id, user.Id), default);

        Assert.NotEqual(before.Password, user.Password);
        Assert.False(user.HasPassword);
        Assert.NotEqual(before.AccessStamp, user.AccessStamp);
        Assert.Equal(user.AccessStamp, Published<UserAccessChanged>().AccessStamp);
        Assert.All(_refreshTokens.Tokens.Where(t => t.UserId == user.Id), t => Assert.NotNull(t.RevokedAt));
    }

    /// <summary>A confirmed account is not touched by the confirmation action, however often it runs.</summary>
    [Fact]
    public async Task Confirming_a_confirmed_account_changes_nothing()
    {
        var user = _repository.Add("anna@example.com");
        var before = (user.Password, user.AccessStamp, user.HasPassword);

        await ConfirmHandler(Changes).HandleAsync(new ConfirmUserEmail(_admin.Id, user.Id), default);

        Assert.Equal(before, (user.Password, user.AccessStamp, user.HasPassword));
        Assert.Empty(_publisher.Published.OfType<UserAccessChanged>());
        Assert.DoesNotContain(_repository.Audit, e => e.Action == AuditActions.EmailConfirmedByAdmin);
    }

    [Fact]
    public async Task Resending_a_link_is_refused_when_confirmed_and_within_the_cooldown()
    {
        var confirmed = _repository.Add("confirmed@example.com");
        var pending = _repository.Add("pending@example.com", confirmed: false);
        var handler = new ResendUserConfirmationHandler(Changes, _repository, _publisher,
            Options.Create(new SignInCodeConfiguration { SignUpLinkEnabled = true }));

        await Assert.ThrowsAsync<EmailAlreadyConfirmedException>(() =>
            handler.HandleAsync(new ResendUserConfirmation(_admin.Id, confirmed.Id), default));

        await handler.HandleAsync(new ResendUserConfirmation(_admin.Id, pending.Id), default);
        var throttled = await Assert.ThrowsAsync<ConfirmationThrottledException>(() =>
            handler.HandleAsync(new ResendUserConfirmation(_admin.Id, pending.Id), default));
        Assert.Equal(TimeSpan.FromMinutes(1), throttled.RetryAfter);

        _time.Advance(TimeSpan.FromMinutes(1));
        await handler.HandleAsync(new ResendUserConfirmation(_admin.Id, pending.Id), default);
        Assert.Collection(_publisher.Published.OfType<SendAccountEmail>(),
            first => Assert.Equal(AccountEmailKind.SignUp, first.Kind),
            second => Assert.Equal(AccountEmailKind.SignUp, second.Kind));
    }

    [Fact]
    public async Task An_unknown_account_is_404()
    {
        await Assert.ThrowsAsync<AdminUserNotFoundException>(() =>
            ConfirmHandler(Changes).HandleAsync(new ConfirmUserEmail(_admin.Id, Guid.NewGuid()), default));
    }

    // --- bulk ---

    [Fact]
    public async Task Bulk_action_reports_refused_accounts_and_does_the_rest()
    {
        var a = _repository.Add("a@example.com");
        var b = _repository.Add("b@example.com");
        var changes = Changes;
        var handler = new BulkUserActionHandler(ConfirmHandler(changes), new BlockUserHandler(changes, _refreshTokens, new FakeUnitOfWork()),
            new UnblockUserHandler(changes), new DeleteUserHandler(changes, _refreshTokens, new FakeUnitOfWork()), new RestoreUserHandler(changes));

        var result = await handler.HandleAsync(new BulkUserAction(_admin.Id, BulkActions.Block, [a.Id, _admin.Id, b.Id, a.Id],
            new BlockUserRequest(null, null, false)), default);

        Assert.Equal([a.Id, b.Id], result.Succeeded);
        var failure = Assert.Single(result.Failed);
        Assert.Equal((_admin.Id, "CANNOT_MODIFY_YOURSELF"), (failure.Id, failure.Code));
        Assert.False(string.IsNullOrWhiteSpace(failure.Reason));
    }

    [Fact]
    public async Task Blocking_and_deleting_end_the_users_sessions()
    {
        var blocked = _repository.Add("blocked@example.com");
        var deleted = _repository.Add("deleted@example.com");
        foreach (var user in new[] { blocked, deleted })
        {
            await _refreshTokens.AddAsync(new RefreshToken(user.Id, Guid.NewGuid(), new string(user == blocked ? 'a' : 'b', 64),
                false, Now, Now.AddDays(1), Now.AddDays(90)), default);
        }

        await new BlockUserHandler(Changes, _refreshTokens, new FakeUnitOfWork()).HandleAsync(new BlockUser(_admin.Id, blocked.Id, null, null, false), default);
        Assert.True(_refreshTokens.Tokens[0].IsRevoked);
        Assert.False(_refreshTokens.Tokens[1].IsRevoked);

        await new DeleteUserHandler(Changes, _refreshTokens, new FakeUnitOfWork()).HandleAsync(new DeleteUser(_admin.Id, deleted.Id), default);
        Assert.True(_refreshTokens.Tokens[1].IsRevoked);
    }

    // --- session ---

    [Fact]
    public async Task Sign_in_of_a_blocked_account_is_403_with_the_end_and_the_shown_reason()
    {
        var users = new FakeUserRepository();
        var user = users.AddUser();
        user.Block(Now.AddDays(1), "spam", true, _admin.Id, Now);
        var kit = new SessionKit(users, _time);
        var cookies = kit.Cookies;

        var error = await Assert.ThrowsAsync<AccountBlockedException>(() =>
            kit.SignIn.HandleAsync(new SignIn(user.Email, "password"), default));

        Assert.Equal((403, "ACCOUNT_BLOCKED"), (error.StatusCode, error.Code));
        Assert.Equal(Now.AddDays(1), error.Details["blockedUntil"]);
        Assert.Equal("spam", error.Details["blockReason"]);
        Assert.Null(cookies.Cookie);
    }

    [Fact]
    public async Task Sign_in_writes_the_access_stamp_into_the_token()
    {
        var users = new FakeUserRepository();
        var user = users.AddUser();
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(user, _repository.UserRole);
        var kit = new SessionKit(users, _time);
        var authenticator = kit.Authenticator;

        await kit.SignIn.HandleAsync(new SignIn(user.Email, "password"), default);

        Assert.Equal(user.AccessStamp, Assert.Single(authenticator.Issued).Stamp);
        Assert.Equal(Now, users.LastSignIn[user.Id]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task IsAuthorized_renews_only_a_stale_token(bool current, bool renewed)
    {
        var (handler, users, cookies, authenticator) = Authorized();
        var user = users.AddUser();
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(user, _repository.UserRole);
        cookies.SignedInUserId = user.Id;
        cookies.SessionStamp = current ? user.AccessStamp.ToString() : Guid.NewGuid().ToString();

        var result = await handler.HandleAsync(default);

        Assert.Equal(user.Id, result?.Id);
        Assert.Equal(renewed, authenticator.Issued.Count == 1);
    }

    [Fact]
    public async Task IsAuthorized_of_a_blocked_account_removes_the_cookie_and_is_403()
    {
        var (handler, users, cookies, _) = Authorized();
        var user = users.AddUser();
        user.Block(null, null, false, _admin.Id, Now);
        cookies.SignedInUserId = user.Id;
        cookies.Set(new() { AccessToken = "old" });

        await Assert.ThrowsAsync<AccountBlockedException>(() => handler.HandleAsync(default));
        Assert.Null(cookies.Cookie);
    }

    [Fact]
    public async Task IsAuthorized_of_a_deleted_account_is_a_guest_without_a_cookie()
    {
        var (handler, users, cookies, _) = Authorized();
        var user = users.AddUser();
        user.MarkDeleted(_admin.Id, Now);
        cookies.SignedInUserId = user.Id;
        cookies.Set(new() { AccessToken = "old" });

        Assert.Null(await handler.HandleAsync(default));
        Assert.Null(cookies.Cookie);
    }

    private (AuthorizedHandler, FakeUserRepository, FakeHttpContextTokenService, FakeAuthenticator) Authorized()
    {
        var users = new FakeUserRepository();
        var kit = new SessionKit(users, _time);
        return (new AuthorizedHandler(users, kit.Cookies, kit.Sessions, kit.SessionsRepository, _time, Options.Create(new AdministrationConfiguration())),
            users, kit.Cookies, kit.Authenticator);
    }

    // --- validation, cursor, CSV ---

    [Theory]
    [InlineData("Administrator", true)]
    [InlineData("user", true)]
    [InlineData("Moderator", false)]
    [InlineData("", false)]
    public void Only_existing_roles_are_accepted(string role, bool valid)
    {
        var result = new ChangeRoleRequestValidator().Validate(new ChangeRoleRequest(role));
        Assert.Equal(valid, result.IsValid);
        if (!valid) Assert.Equal(ValidationCodes.InvalidRole, result.Errors.Single().ErrorCode);
    }

    [Fact]
    public void Unknown_module_keys_are_rejected()
    {
        var result = new SetModulesRequestValidator().Validate(new SetModulesRequest(["dashboard", "finance"]));
        Assert.Equal(ValidationCodes.InvalidModule, Assert.Single(result.Errors).ErrorCode);
    }

    [Fact]
    public void A_block_ending_in_the_past_or_with_a_long_reason_is_rejected()
    {
        var validator = new BlockUserRequestValidator(_time);
        var result = validator.Validate(new BlockUserRequest(Now.AddMinutes(-1), new string('x', 501), true));

        Assert.Equal([ValidationCodes.DateInPast, "MaximumLengthValidator"], result.Errors.Select(e => e.ErrorCode));
        Assert.True(validator.Validate(new BlockUserRequest(null, null, false)).IsValid);
    }

    [Fact]
    public void Bulk_request_needs_a_known_action_at_most_100_ids_and_a_block_for_blocking()
    {
        var validator = new BulkUserRequestValidator(_time);

        Assert.Equal(ValidationCodes.InvalidAction,
            validator.Validate(new BulkUserRequest("nuke", [Guid.NewGuid()], null)).Errors.Single().ErrorCode);
        Assert.Equal(ValidationCodes.TooManyItems,
            validator.Validate(new BulkUserRequest("delete", Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToList(), null))
                .Errors.Single().ErrorCode);
        Assert.False(validator.Validate(new BulkUserRequest("block", [Guid.NewGuid()], null)).IsValid);
        Assert.True(validator.Validate(new BulkUserRequest("confirm-email", [Guid.NewGuid()], null)).IsValid);
    }

    [Fact]
    public void Cursor_round_trips_and_garbage_is_a_validation_error()
    {
        var id = Guid.NewGuid();
        Assert.Equal((Now, id), AdminCursor.Decode(AdminCursor.Encode(Now, id)));
        Assert.Throws<InvalidAdminCursorException>(() => AdminCursor.Decode("not-a-cursor"));
    }

    [Theory]
    [InlineData("Anna", "\"Anna\"")]
    [InlineData("=HYPERLINK(1)", "\"'=HYPERLINK(1)\"")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    public void Csv_cells_are_quoted_and_formulas_neutralized(string value, string expected) =>
        Assert.Equal(expected, ExportAdminUsersHandler.Cell(value));
}
