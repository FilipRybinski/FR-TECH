using System.ComponentModel.DataAnnotations;

namespace Mailer.Core.DTO;

public sealed record MailgunDeliveryDto(Guid Id, string Recipient,
    [property: AllowedValues(MailgunDeliveryDto.Delivered, MailgunDeliveryDto.TemporaryFailure, MailgunDeliveryDto.PermanentFailure)]
    string Status, DateTime OccurredAt)
{
    public const string Delivered = "delivered";
    public const string TemporaryFailure = "temporary_fail";
    public const string PermanentFailure = "permanent_fail";
}
