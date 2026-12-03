using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Meerkat.Plugins.Moonlight.Hosts;

/// <summary>
/// Where a Sunshine host is reached: a name or an IP address, with the port of its HTTP service where that
/// is not the usual one. Only what passes <see cref="TryParse"/> ever reaches a command line or a request.
/// </summary>
public sealed partial record HostAddress
{
    public const int DefaultPort = 47989;

    private HostAddress(string host, int port)
    {
        Host = host;
        Port = port;
    }

    /// <summary>The name or IP address, an IPv6 address without brackets.</summary>
    public string Host { get; }

    public int Port { get; }

    /// <summary>As it is handed to Moonlight and shown: with the port only where it matters.</summary>
    public string Text => Port == DefaultPort ? Host : $"{Bracketed}:{Port.ToString(CultureInfo.InvariantCulture)}";

    private string Bracketed => Host.Contains(':') ? $"[{Host}]" : Host;

    /// <summary>The host asked for its state; Sunshine answers this without a pairing.</summary>
    public Uri ServerInfo => new($"http://{Bracketed}:{Port}/serverinfo?uniqueid=0123456789ABCDEF");

    /// <summary>The page of Sunshine's own web interface on which a PIN is entered; it listens one port above.</summary>
    public Uri PinPage => new($"https://{Bracketed}:{Port + 1}/pin");

    public static HostAddress? From(IPAddress address, int port = DefaultPort) => TryParse(
        address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]:{port}" : $"{address}:{port}");

    /// <summary>Null for anything but "name", "name:port", an IP address or "[IPv6]:port".</summary>
    public static HostAddress? TryParse(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > 270)
        {
            return null;
        }

        var host = value;
        var port = DefaultPort;
        var isIpv6 = false;
        if (value.StartsWith('['))
        {
            var end = value.IndexOf(']');
            if (end < 0 || (end + 1 < value.Length && value[end + 1] != ':'))
            {
                return null;
            }

            host = value[1..end];
            isIpv6 = true;
            if (end + 1 < value.Length && !TryParsePort(value[(end + 2)..], out port))
            {
                return null;
            }
        }
        else if (value.Count(character => character == ':') == 1)
        {
            var colon = value.IndexOf(':');
            host = value[..colon];
            if (!TryParsePort(value[(colon + 1)..], out port))
            {
                return null;
            }
        }
        else if (value.Contains(':'))
        {
            isIpv6 = true;
        }

        if (isIpv6)
        {
            // A zone ("%eth0") is no use to Moonlight.
            return !host.Contains('%') && IPAddress.TryParse(host, out var address) && address.AddressFamily == AddressFamily.InterNetworkV6
                ? new HostAddress(address.ToString(), port)
                : null;
        }

        return NamePattern().IsMatch(host) ? new HostAddress(host.TrimEnd('.'), port) : null;
    }

    public bool Equals(HostAddress? other) =>
        other is not null && Port == other.Port && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(Host.ToUpperInvariant(), Port);

    public override string ToString() => Text;

    // The web interface sits one port above, which has to exist as well.
    private static bool TryParsePort(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is > 0 and < 65535;

    // Labels of letters, digits, "_" and "-"; none starts with "-", so nothing passes for an option.
    [GeneratedRegex(@"^(?=.{1,253}\z)[A-Za-z0-9_]([A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?(\.[A-Za-z0-9_]([A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?)*\.?\z")]
    private static partial Regex NamePattern();
}
