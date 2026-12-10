namespace Identity.Application.Handlers.Logout;

public interface ILogoutHandler
{
    Task<bool> HandleAsync(CancellationToken cancellationToken);
}
