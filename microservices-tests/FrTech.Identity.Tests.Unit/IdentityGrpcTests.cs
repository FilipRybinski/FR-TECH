using Identity.Application.Queries.SignUp;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Identity.Api.Grpc;
using Identity.Application.Admin;
using Identity.Application.Queries.CreateUnsubscribeLink;
using Identity.Application.Queries.GetInternalUser;
using Identity.Application.Queries.SignIn;
using Identity.Core.DTO;
using InternalClient.Grpc.Identity;
using Shared.Core.Abstractions;
using Shared.Core.Access;

namespace FrTech.Identity.Tests.Unit;

public sealed class IdentityGrpcTests
{
    private readonly CallContext _context = new();

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public async Task Rejects_batches_outside_supported_range(int count)
    {
        var request = new UsersRequest { Ids = { Enumerable.Repeat(Guid.NewGuid().ToString(), count) } };

        var error = await Assert.ThrowsAsync<RpcException>(() => CreateService().GetUsers(request, _context));

        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
    }

    [Fact]
    public async Task Rejects_malformed_user_id()
    {
        var request = new UsersRequest { Ids = { Guid.NewGuid().ToString(), "bad-id" } };

        var error = await Assert.ThrowsAsync<RpcException>(() => CreateService().GetUsers(request, _context));

        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
    }

    [Fact]
    public async Task Returns_not_found_for_missing_user()
    {
        var request = new UserRequest { Id = Guid.NewGuid().ToString() };

        var error = await Assert.ThrowsAsync<RpcException>(() => CreateService().GetUser(request, _context));

        Assert.Equal(StatusCode.NotFound, error.StatusCode);
    }

    [Fact]
    public async Task Rejects_malformed_timestamp()
    {
        var request = new AccessChangesRequest { Since = new Timestamp { Nanos = -1 } };

        var error = await Assert.ThrowsAsync<RpcException>(() => CreateService().GetAccessChanges(request, _context));

        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
    }

    [Fact]
    public async Task Maps_access_changes_to_protobuf_with_utc_timestamps()
    {
        var changedAt = new DateTime(2026, 12, 9);
        var change = new UserAccessChanged(Guid.NewGuid(), Guid.NewGuid(), changedAt);
        var since = DateTime.SpecifyKind(changedAt.AddHours(-1), DateTimeKind.Utc);
        var service = CreateService(new QueryHandler<GetAccessChanges, IReadOnlyList<UserAccessChanged>>(query =>
        {
            Assert.Equal(since, query.Since);
            return [change];
        }));

        var reply = await service.GetAccessChanges(new AccessChangesRequest { Since = Timestamp.FromDateTime(since) },
            _context);

        var actual = Assert.Single(reply.Changes);
        Assert.Equal(change.UserId.ToString(), actual.UserId);
        Assert.Equal(change.AccessStamp.ToString(), actual.AccessStamp);
        var actualChangedAt = actual.ChangedAt.ToDateTime();
        Assert.Equal(changedAt, actualChangedAt);
        Assert.Equal(DateTimeKind.Utc, actualChangedAt.Kind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tells_whether_the_email_address_is_confirmed(bool confirmed)
    {
        var user = new InternalUserDto(Guid.NewGuid(), "anna@example.com", true, "pl", confirmed);
        var service = CreateService(user: user);

        var single = await service.GetUser(new UserRequest { Id = user.Id.ToString() }, _context);
        var batch = await service.GetUsers(new UsersRequest { Ids = { user.Id.ToString() } }, _context);

        Assert.Equal(confirmed, single.EmailConfirmed);
        Assert.Equal(confirmed, Assert.Single(batch.Users).EmailConfirmed);
    }

    private static IdentityGrpcService CreateService(
        IQueryHandler<GetAccessChanges, IReadOnlyList<UserAccessChanged>>? accessChanges = null,
        InternalUserDto? user = null) =>
        new(new QueryHandler<GetInternalUser, InternalUserDto?>(_ => user),
            new QueryHandler<GetInternalUsers, InternalUsersDto>(_ => user is null
                ? throw new InvalidOperationException()
                : new InternalUsersDto([user])),
            new QueryHandler<CreateUnsubscribeLink, UnsubscribeLinkDto?>(_ => throw new InvalidOperationException()),
            accessChanges ?? new QueryHandler<GetAccessChanges, IReadOnlyList<UserAccessChanged>>(
                _ => throw new InvalidOperationException()));

    [Fact]
    public async Task Issues_the_sign_in_code_only_in_the_reply_and_an_empty_reply_means_send_nothing()
    {
        var expires = DateTime.UtcNow.AddMinutes(5);
        IssueSignInCode? asked = null;
        var given = new QueryHandler<IssueSignInCode, IssuedSignInCode?>(q =>
        {
            asked = q;
            return new IssuedSignInCode("042917", "anna@example.com", "pl", expires);
        });
        var userId = Guid.NewGuid();
        var requestId = Guid.NewGuid();

        var request = new IssueSignInCodeRequest
        {
            UserId = userId.ToString(), RequestId = requestId.ToString(),
        };
        var reply = await new SignInCodeIssuerGrpcService(given, NoSignUpLink, NoDisableLink).IssueSignInCode(request, _context);

        Assert.Equal(("042917", "pl", "anna@example.com", expires), (reply.Code, reply.Language, reply.Email, reply.ExpiresAt.ToDateTime()));
        Assert.Equal((userId, requestId), (asked!.UserId, asked.RequestId));
        var none = await new SignInCodeIssuerGrpcService(new QueryHandler<IssueSignInCode, IssuedSignInCode?>(_ => null), NoSignUpLink, NoDisableLink)
            .IssueSignInCode(request, _context);
        Assert.Equal(string.Empty, none.Code);
    }

    private static QueryHandler<IssueSignUpLink, SignUpLinkDelivery?> NoSignUpLink => new(_ => null);

    private static QueryHandler<global::Identity.Application.Account.IssueTwoFactorDisableLink, global::Identity.Application.Account.TwoFactorDisableLinkDelivery?> NoDisableLink => new(_ => null);

    [Fact]
    public async Task Private_registration_reply_contains_the_link_only_for_the_requested_ticket()
    {
        var id = Guid.NewGuid();
        const string url = "https://fr-tech.pl/complete-sign-up#token=fixture-only";
        var service = new SignInCodeIssuerGrpcService(new QueryHandler<IssueSignInCode, IssuedSignInCode?>(_ => null),
            new QueryHandler<IssueSignUpLink, SignUpLinkDelivery?>(q => q.RequestId == id
                ? new SignUpLinkDelivery(url, "anna@example.com", "en") : null), NoDisableLink);

        var reply = await service.IssueSignUpLink(new IssueSignUpLinkRequest { RequestId = id.ToString() }, _context);
        Assert.Equal((url, "anna@example.com", "en"), (reply.Url, reply.Email, reply.Language));
        Assert.Empty((await service.IssueSignUpLink(new IssueSignUpLinkRequest { RequestId = Guid.NewGuid().ToString() }, _context)).Url);
    }

    private sealed class QueryHandler<TQuery, TResult>(Func<TQuery, TResult> handle) : IQueryHandler<TQuery, TResult>
        where TQuery : class, IQuery<TResult>
    {
        public Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(handle(query));
    }

    private sealed class CallContext : ServerCallContext
    {
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override string MethodCore => throw new NotSupportedException();
        protected override string HostCore => throw new NotSupportedException();
        protected override string PeerCore => throw new NotSupportedException();
        protected override DateTime DeadlineCore => throw new NotSupportedException();
        protected override Metadata RequestHeadersCore => throw new NotSupportedException();
        protected override Metadata ResponseTrailersCore => throw new NotSupportedException();
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore => throw new NotSupportedException();
        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) =>
            throw new NotSupportedException();
        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) =>
            throw new NotSupportedException();
    }
}
