using System.Net;
using System.Net.Sockets;
using Identity.Application.Security;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>Signed-in devices (D-U7).</summary>
public sealed record GetSessions(Guid UserId) : IQuery<IReadOnlyList<SessionDto>>;

/// <summary>Signs one other device out at once.</summary>
public sealed record RevokeSession(Guid UserId, Guid SessionId) : ICommand;

/// <summary>"Wyloguj wszystkie inne".</summary>
public sealed record RevokeOtherSessions(Guid UserId) : IQuery<RevokedSessionsDto>;

public sealed class GetSessionsHandler(IUserSessionRepository sessions, AccountActions actions)
    : IQueryHandler<GetSessions, IReadOnlyList<SessionDto>>
{
    public async Task<IReadOnlyList<SessionDto>> HandleAsync(GetSessions query, CancellationToken cancellationToken)
    {
        var current = await actions.CurrentSessionAsync(cancellationToken);
        var list = await sessions.GetActiveAsync(query.UserId, actions.Now, cancellationToken);
        // "To urządzenie" first, the rest by last activity.
        return list
            .OrderByDescending(s => s.Id == current)
            .ThenByDescending(s => s.LastSeenAt)
            .Select(s => new SessionDto(s.Id, s.Id == current, s.Browser, s.Os, Device(s.Device), Method(s.Method),
                MaskIp(s.IpAddress), s.CreatedAt, s.LastSeenAt))
            .ToList();
    }

    private static string Device(SessionDevice device) => device switch
    {
        SessionDevice.Mobile => "mobile",
        SessionDevice.Tablet => "tablet",
        _ => "desktop",
    };

    private static string Method(SessionMethod method) => SignInFlow.MethodName(method);

    /// <summary>
    /// Enough to tell home from work, not enough to locate anyone: <c>83.24.•.•</c>, IPv6 <c>2a02:a311:•</c>.
    /// </summary>
    public static string? MaskIp(string? address)
    {
        if (address is null || !IPAddress.TryParse(address, out var ip))
        {
            return null;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var parts = ip.ToString().Split('.');
            return $"{parts[0]}.{parts[1]}.•.•";
        }

        var groups = ip.ToString().Split(':');
        return $"{groups[0]}:{groups.ElementAtOrDefault(1)}:•";
    }
}

public sealed class RevokeSessionHandler(AccountActions actions) : ICommandHandler<RevokeSession>
{
    public async Task HandleAsync(RevokeSession command, CancellationToken cancellationToken)
    {
        if (await actions.CurrentSessionAsync(cancellationToken) == command.SessionId)
        {
            throw new CannotRevokeCurrentSessionException();
        }

        var user = await actions.LoadAsync(command.UserId, cancellationToken);
        // The signed-out device still holds a session token for up to 15 minutes; the new stamp makes it stale at once.
        if (await actions.SignOutDevicesAsync(user, command.SessionId, cancellationToken) == 0)
        {
            throw new SessionNotFoundException();
        }
    }
}

public sealed class RevokeOtherSessionsHandler(AccountActions actions) : IQueryHandler<RevokeOtherSessions, RevokedSessionsDto>
{
    public async Task<RevokedSessionsDto> HandleAsync(RevokeOtherSessions query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        return new RevokedSessionsDto(await actions.SignOutDevicesAsync(user, sessionId: null, cancellationToken));
    }
}
