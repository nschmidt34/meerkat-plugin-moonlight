using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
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

/// <summary>
/// The ARP table: <c>/proc/net/arp</c> on Linux, the table of the IP Helper of Windows (<c>arp -a</c> shows
/// the same) there. Only IPv4, which is what Sunshine hosts are looked for by.
/// </summary>
/// <param name="path">A file in the format of <c>/proc/net/arp</c> to read instead of the table of the system.</param>
public sealed partial class NeighborTable(string? path = null) : INeighborTable
{
    public IReadOnlyDictionary<IPAddress, string> Read()
    {
        try
        {
            return path is null && OperatingSystem.IsWindows()
                ? ParseWindows(ReadWindowsTable())
                : Parse(File.ReadLines(path ?? "/proc/net/arp"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Dictionary<IPAddress, string>();
        }
    }

    /// <summary>Reads the format of <c>/proc/net/arp</c>.</summary>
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

    /// <summary>
    /// Reads what <c>GetIpNetTable</c> of Windows fills in: the number of entries, then per entry (MIB_IPNETROW,
    /// 24 bytes) the interface, the length of the hardware address, its 8 bytes, the IP address in network order
    /// and the type. Only dynamic and static entries are those of a neighbour that was seen; the rest is
    /// invalid or unreachable. Entries of a group and of the whole network (multicast and broadcast) are no neighbours either.
    /// </summary>
    public static IReadOnlyDictionary<IPAddress, string> ParseWindows(ReadOnlySpan<byte> table)
    {
        const int Row = 24;
        const int Dynamic = 3;
        const int Static = 4;
        const string BroadcastHardware = "FF:FF:FF:FF:FF:FF";
        var neighbors = new Dictionary<IPAddress, string>();
        if (table.Length < 4)
        {
            return neighbors;
        }

        var count = (int)Math.Min(BitConverter.ToUInt32(table), (uint)((table.Length - 4) / Row));
        for (var index = 0; index < count; index++)
        {
            var row = table.Slice(4 + (index * Row), Row);
            var length = BitConverter.ToUInt32(row[4..]);
            var type = BitConverter.ToUInt32(row[20..]);
            var address = new IPAddress(row.Slice(16, 4));
            if (length == 6
                && type is Dynamic or Static
                && !IsNotANeighbor(address)
                && Normalize(string.Join(':', row.Slice(8, 6).ToArray().Select(part => part.ToString("X2", CultureInfo.InvariantCulture)))) is { } hardware
                && hardware != BroadcastHardware)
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

    private static bool IsNotANeighbor(IPAddress address)
    {
        return address.GetAddressBytes()[0] >= 224 || address.Equals(IPAddress.Any);
    }

    private static byte[] ReadWindowsTable()
    {
        const uint InsufficientBuffer = 122;
        uint size = 0;
        byte[]? buffer = null;

        // The table may grow between the question for its size and the answer: ask again.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var result = GetIpNetTable(buffer, ref size, order: false);
            if (result == 0)
            {
                return buffer is null ? [] : buffer.AsSpan(0, (int)size).ToArray();
            }

            if (result != InsufficientBuffer)
            {
                break;
            }

            buffer = new byte[size];
        }

        return [];
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetIpNetTable(byte[]? table, ref uint size, [MarshalAs(UnmanagedType.Bool)] bool order);

    [GeneratedRegex(@"^([0-9A-F]{2}:){5}[0-9A-F]{2}\z")]
    private static partial Regex HardwareAddress();
}
