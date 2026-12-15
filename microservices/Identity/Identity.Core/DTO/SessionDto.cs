using System.ComponentModel.DataAnnotations;
namespace Identity.Core.DTO;

/// <summary>One signed-in device in Settings → Bezpieczeństwo (docs/ARCHITECTURE.md § 3.2 D-U7).</summary>
/// <param name="Current">The session of this request ("To urządzenie").</param>
/// <param name="Browser">E.g. <c>Chrome</c>; empty when unknown.</param>
/// <param name="Os">E.g. <c>Windows</c>; empty when unknown.</param>
/// <param name="Device"><c>desktop</c>, <c>mobile</c> or <c>tablet</c>.</param>
/// <param name="Method"><c>password</c> or <c>google</c>.</param>
/// <param name="IpMasked">Partly hidden address, e.g. <c>83.24.•.•</c>; null when unknown.</param>
public sealed record SessionDto(
    Guid Id,
    bool Current,
    string Browser,
    string Os,
    [property: AllowedValues("desktop", "mobile", "tablet")] string Device,
    [property: AllowedValues("password", "google", "email-code")] string Method,
    string? IpMasked,
    DateTime CreatedAt,
    DateTime LastSeenAt);
