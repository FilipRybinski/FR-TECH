using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Mailer.Core.DTO;
using Mailer.Core.Entities;
using Microsoft.Extensions.Options;

namespace Mailer.Infrastructure.Webhooks;

internal sealed class MailgunWebhookOptions
{
    public string? SigningKey { get; set; }
}

public sealed record MailgunWebhookRequest(
    MailgunWebhookSignature? Signature,
    [property: JsonPropertyName("event-data")] MailgunWebhookEvent? EventData);

public sealed record MailgunWebhookSignature(
    string? Timestamp, string? Token, string? Signature,
    [property: JsonPropertyName("parent-signature")] string? ParentSignature);

public sealed record MailgunWebhookEvent(string? Id, string? Event, string? Severity, string? Recipient, double? Timestamp);

public sealed class MailgunWebhook
{
    private readonly string? _signingKey;
    private readonly TimeProvider _clock;

    internal MailgunWebhook(IOptions<MailgunWebhookOptions> options, TimeProvider clock)
    {
        _signingKey = options.Value.SigningKey;
        _clock = clock;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_signingKey);

    public MailgunDelivery? ReadDelivery(MailgunWebhookRequest request)
    {
        if (!IsConfigured || request.Signature is not { Timestamp.Length: > 0 and <= 12, Token.Length: > 0 and <= 128 } signature
            || !long.TryParse(signature.Timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return null;
        }

        var now = _clock.GetUtcNow();
        // Mailgun may retry a failure callback for up to eight hours.
        if (seconds < now.AddHours(-8).ToUnixTimeSeconds() || seconds > now.AddMinutes(5).ToUnixTimeSeconds())
        {
            return null;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(_signingKey!),
            Encoding.UTF8.GetBytes(signature.Timestamp + signature.Token));
        if (!SignatureMatches(signature.Signature, expected) && !SignatureMatches(signature.ParentSignature, expected))
        {
            return null;
        }

        if (request.EventData is not { Id.Length: > 0 and <= 128, Timestamp: { } timestamp } data
            || !double.IsFinite(timestamp) || timestamp <= 0 || timestamp > now.AddMinutes(5).ToUnixTimeSeconds())
        {
            return null;
        }

        var status = (data.Event, data.Severity) switch
        {
            ("delivered", _) => MailgunDeliveryDto.Delivered,
            ("failed", "temporary") => MailgunDeliveryDto.TemporaryFailure,
            ("failed", "permanent") => MailgunDeliveryDto.PermanentFailure,
            _ => null
        };
        if (status is null) return null;

        var occurredAt = DateTime.UnixEpoch.AddSeconds(timestamp);
        // Mailgun event IDs are unique within a day.
        var eventKey = Hash($"{occurredAt.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}:{data.Id}");
        return new MailgunDelivery(eventKey, Hash(signature.Token), MaskRecipient(data.Recipient), status, occurredAt);
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static bool SignatureMatches(string? signature, byte[] expected)
    {
        if (signature?.Length != 64) return false;
        Span<byte> actual = stackalloc byte[32];
        return Convert.FromHexString(signature, actual, out _, out _) == System.Buffers.OperationStatus.Done
            && CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static string MaskRecipient(string? recipient)
    {
        if (recipient is null || recipient.Length > 254) return "***";

        var separator = recipient.LastIndexOf('@');
        return separator > 0 && separator < recipient.Length - 1 ? $"***{recipient[separator..]}" : "***";
    }
}
