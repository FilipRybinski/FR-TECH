using System.Net;
using System.Net.Sockets;

namespace Identity.Application.Security;

internal static class SignUpNetwork
{
    internal static string Key(string? value)
    {
        if (!IPAddress.TryParse(value, out var address)) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes).ToString();
    }
}
