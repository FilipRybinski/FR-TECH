using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignUp;

public sealed class SignUpHandler(
    ISignUpCounterRepository counters,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IRequestClient client,
    IRequestLanguage requestLanguage,
    TimeProvider timeProvider,
    IOptions<SignInCodeConfiguration> features,
    IOptions<SignUpLimitsConfiguration> limits,
    ILogger<SignUpHandler>? logger = null) : ICommandHandler<SignUp>
{
    public async Task HandleAsync(SignUp command, CancellationToken cancellationToken)
    {
        if (!features.Value.SignUpLinkEnabled) throw new SignUpUnavailableException();

        var email = _Identity.NormalizeEmail(command.Email);
        var language = PreferenceValues.TryParseLanguage(command.Language, out var chosen) ? chosen : requestLanguage.Get();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var clientKey = SignUpNetwork.Key(client.IpAddress);
        var poolCount = 0;
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            poolCount = 0;
            if (!await counters.TryReserveAsync($"ip:{clientKey}", limits.Value.PerIpPerDay, now, ct))
            {
                throw new TooManySignInAttemptsException(now.Date.AddDays(1) - now);
            }

            // Do the same work for every address. The shared budget counts requests, whether or not mail will be sent.
            poolCount = await counters.ReserveAsync("global", limits.Value.GlobalPerDay, now, ct);
            if (poolCount > 0)
            {
                await publisher.PublishAsync(new SendAccountEmail(Guid.CreateVersion7(), Guid.Empty, AccountEmailKind.SignUp, email,
                    PreferenceValues.ToValue(language ?? UserPreferences.DefaultLanguage), now), ct);
                await unitOfWork.SaveChangesAsync(ct);
            }
        }, cancellationToken);

        // After the commit: a count from a transaction that rolled back would warn about a unit that was returned.
        MailPoolWarning.Report(logger, poolCount, limits.Value.GlobalPerDay);
    }
}
