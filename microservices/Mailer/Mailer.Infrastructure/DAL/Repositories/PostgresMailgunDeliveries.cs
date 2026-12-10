using Mailer.Core.Abstractions;
using Mailer.Core.DTO;
using Mailer.Core.Entities;
using Mailer.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Mailer.Infrastructure.DAL.Repositories;

internal sealed class PostgresMailgunDeliveries(MailerDbContext dbContext) : IMailgunDeliveries
{
    public async Task RecordAsync(MailgunDelivery delivery, CancellationToken cancellationToken)
    {
        // The column stores UTC as a timestamp without time zone.
        var occurredAt = DateTime.SpecifyKind(delivery.OccurredAt, DateTimeKind.Unspecified);
        // Retried events and repeated signature tokens are acknowledged atomically.
        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO "MailgunDeliveries" ("Id", "EventKey", "ReplayTokenHash", "Recipient", "Status", "OccurredAt")
            VALUES ({delivery.Id}, {delivery.EventKey}, {delivery.ReplayTokenHash}, {delivery.Recipient},
                {delivery.Status}, {occurredAt})
            ON CONFLICT DO NOTHING
            """, cancellationToken);
    }

    public async Task<IReadOnlyList<MailgunDeliveryDto>> ListRecentAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<MailgunDelivery>().AsNoTracking()
            .OrderByDescending(delivery => delivery.OccurredAt)
            .ThenByDescending(delivery => delivery.Id)
            .Take(100)
            .Select(delivery => new MailgunDeliveryDto(delivery.Id, delivery.Recipient, delivery.Status, delivery.OccurredAt))
            .ToListAsync(cancellationToken);
}
