using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mailer.Core.DTO;
using Mailer.Core.Entities;
using Mailer.Infrastructure.Webhooks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Mailer.Tests.Unit;

public sealed class MailgunWebhookTests
{
    private const string SigningKey = "test-webhook-key";
    private const string Token = "test-webhook-token";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1770919268);
    private readonly MailgunWebhook _webhook = new(
        Options.Create(new MailgunWebhookOptions { SigningKey = SigningKey }), new FakeTimeProvider(Now));

    [Theory]
    [InlineData("delivered", null, MailgunDeliveryDto.Delivered)]
    [InlineData("failed", "temporary", MailgunDeliveryDto.TemporaryFailure)]
    [InlineData("failed", "permanent", MailgunDeliveryDto.PermanentFailure)]
    public void Signed_delivery_events_return_normalized_status_and_masked_recipient(string eventName, string? severity,
        string expectedStatus)
    {
        var eventData = new MailgunWebhookEvent("event-id", eventName, severity, "alice@example.test", 1770919267.25);
        var request = new MailgunWebhookRequest(Sign(), eventData);

        var delivery = Assert.IsType<MailgunDelivery>(_webhook.ReadDelivery(request));

        Assert.Equal(expectedStatus, delivery.Status);
        Assert.Equal("***@example.test", delivery.Recipient);
        Assert.Equal(Now.UtcDateTime.AddMilliseconds(-750), delivery.OccurredAt);
    }

    [Fact]
    public void A_delivery_from_a_subaccount_can_be_verified_with_the_parent_signature()
    {
        const string payload = """
            {
                "signature": {
                    "timestamp": "1770919268",
                    "token": "test-webhook-token",
                    "signature": "invalid",
                    "parent-signature": "SIGNATURE"
                },
                "event-data": {
                    "id": "test-event",
                    "event": "delivered",
                    "recipient": "[REDACTED]",
                    "timestamp": 1770919267
                }
            }
            """;
        var request = JsonSerializer.Deserialize<MailgunWebhookRequest>(payload.Replace("SIGNATURE", Sign().Signature!),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal("***", _webhook.ReadDelivery(request!)?.Recipient);
    }

    [Theory]
    [InlineData(-28900)]
    [InlineData(301)]
    public void Signed_events_outside_the_timestamp_window_are_rejected(int offsetSeconds)
    {
        var request = new MailgunWebhookRequest(Sign(offsetSeconds: offsetSeconds), Event());

        Assert.Null(_webhook.ReadDelivery(request));
    }

    [Fact]
    public void An_invalid_signature_does_not_authorize_an_event() =>
        Assert.Null(_webhook.ReadDelivery(new MailgunWebhookRequest(Sign() with { Token = "modified-token" }, Event())));

    [Fact]
    public void Unsupported_events_are_ignored() =>
        Assert.Null(_webhook.ReadDelivery(new MailgunWebhookRequest(Sign(), Event() with { Event = "opened" })));

    [Fact]
    public void Retried_events_keep_the_event_key_even_if_their_signature_token_changes()
    {
        var first = _webhook.ReadDelivery(new MailgunWebhookRequest(Sign(), Event()));
        var retry = _webhook.ReadDelivery(new MailgunWebhookRequest(Sign(token: "retry-token"), Event()));

        Assert.NotNull(first);
        Assert.NotNull(retry);
        Assert.Equal(first.EventKey, retry.EventKey);
        Assert.NotEqual(first.ReplayTokenHash, retry.ReplayTokenHash);
    }

    private static MailgunWebhookEvent Event() =>
        new("event-id", "delivered", null, "alice@example.test", Now.ToUnixTimeSeconds());

    private static MailgunWebhookSignature Sign(int offsetSeconds = 0, string token = Token)
    {
        var timestamp = (Now.ToUnixTimeSeconds() + offsetSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(SigningKey),
            Encoding.UTF8.GetBytes(timestamp + token)));
        return new MailgunWebhookSignature(timestamp, token, signature, null);
    }
}
