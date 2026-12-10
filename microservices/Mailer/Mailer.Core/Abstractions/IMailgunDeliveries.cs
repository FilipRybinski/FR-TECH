using Mailer.Core.DTO;
using Mailer.Core.Entities;

namespace Mailer.Core.Abstractions;

public interface IMailgunDeliveries
{
    Task RecordAsync(MailgunDelivery delivery, CancellationToken cancellationToken);
    Task<IReadOnlyList<MailgunDeliveryDto>> ListRecentAsync(CancellationToken cancellationToken);
}
