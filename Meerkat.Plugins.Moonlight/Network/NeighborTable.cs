using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Meerkat.Plugins.Moonlight.Network;

/// <summary>
/// The hardware addresses of the neighbours this computer talked to lately. A computer keeps that address
/// when it starts another system, even if it gets another IP address there.
/// </summary>
public interface INeighborTable
{
    /// <summary>The hardware address by IP address.</summary>
    IReadOnlyDictionary<IPAddress, string> Read();
}

public sealed partial class NeighborTable(string path = "/proc/net/arp") : INeighborTable
{
    public IReadOnlyDictionary<IPAddress, string> Read()
    {
        try
        {
            return Parse(File.ReadLines(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Dictionary<IPAddress, string>();
        }
    }

    public static IReadOnlyDictionary<IPAddress, string> Parse(IEnumerable<string> lines)
    {
        var neighbors = new Dictionary<IPAddress, string>();
        foreach (var line in lines.Skip(1))
        {
            // IP address, hardware type, flags, hardware address, mask, device. Flag 2 marks a complete entry.
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 6
                && IPAddress.TryParse(parts[0], out var address)
                && int.TryParse(parts[2].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var flags)
                && (flags & 2) != 0
                && Normalize(parts[3]) is { } hardware)
            {
                neighbors[address] = hardware;
            }
        }

        return neighbors;
    }

    /// <summary>"AA:BB:CC:DD:EE:FF", or null for anything else and for an empty address.</summary>
    public static string? Normalize(string? hardwareAddress)
    {
        var value = hardwareAddress?.Trim().ToUpperInvariant().Replace('-', ':');
        return value is not null && HardwareAddress().IsMatch(value) && value != "00:00:00:00:00:00" ? value : null;
    }

    [GeneratedRegex(@"^([0-9A-F]{2}:){5}[0-9A-F]{2}\z")]
    private static partial Regex HardwareAddress();
}
