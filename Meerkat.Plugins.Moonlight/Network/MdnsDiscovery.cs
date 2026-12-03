using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Meerkat.Plugins.Moonlight.Hosts;

namespace Meerkat.Plugins.Moonlight.Network;

/// <summary>A host that answered a question to the local network.</summary>
public sealed record DiscoveredHost(string Name, HostAddress Address);

public interface IHostDiscovery
{
    Task<IReadOnlyList<DiscoveredHost>> DiscoverAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Asks the local network once for <c>_nvstream._tcp</c>, the service Sunshine announces. This is a
/// one-shot query of multicast DNS (RFC 6762, 5.1): sent from a port of its own and answered straight to
/// it, so it needs neither a service on this computer nor the port of one.
/// </summary>
public sealed class MdnsDiscovery(IPEndPoint? target = null, TimeSpan? wait = null) : IHostDiscovery
{
    public const string Service = "_nvstream._tcp.local";

    private const int MaxHosts = 64;
    private const int PointerRecord = 12;
    private const int ServiceRecord = 33;

    private readonly IPEndPoint _target = target ?? new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);
    private readonly TimeSpan _wait = wait ?? TimeSpan.FromSeconds(1.5);

    public async Task<IReadOnlyList<DiscoveredHost>> DiscoverAsync(CancellationToken cancellationToken)
    {
        var answers = await Task.WhenAll(LocalAddresses().Select(local => AskAsync(local, cancellationToken)));
        return [.. answers.SelectMany(found => found).DistinctBy(host => host.Address).Take(MaxHosts)];
    }

    public static byte[] Query()
    {
        var packet = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in Service.Split('.'))
        {
            packet.Add((byte)label.Length);
            packet.AddRange(Encoding.ASCII.GetBytes(label));
        }

        // The end of the name, then type PTR and class IN, with the bit that asks for a unicast answer.
        packet.AddRange([0, 0, PointerRecord, 0x80, 1]);
        return [.. packet];
    }

    /// <summary>The hosts an answer names, each at the address it came from and the port it states.</summary>
    public static IReadOnlyList<DiscoveredHost> ParseAnswer(byte[] packet, IPAddress sender)
    {
        if (packet.Length < 12 || (packet[2] & 0x80) == 0)
        {
            return [];
        }

        var instances = new List<string>();
        var ports = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var offset = 12;
        for (var question = ReadNumber(packet, 4); question > 0; question--)
        {
            if (!TryReadName(packet, ref offset, out _) || (offset += 4) > packet.Length)
            {
                return [];
            }
        }

        var records = ReadNumber(packet, 6) + ReadNumber(packet, 8) + ReadNumber(packet, 10);
        for (var index = 0; index < records; index++)
        {
            if (!TryReadName(packet, ref offset, out var name) || offset + 10 > packet.Length)
            {
                break;
            }

            var type = ReadNumber(packet, offset);
            var length = ReadNumber(packet, offset + 8);
            var data = offset + 10;
            offset = data + length;
            if (offset > packet.Length)
            {
                break;
            }

            if (type == PointerRecord && name.Equals(Service, StringComparison.OrdinalIgnoreCase))
            {
                var at = data;
                if (TryReadName(packet, ref at, out var instance) && instance.EndsWith("." + Service, StringComparison.OrdinalIgnoreCase))
                {
                    instances.Add(instance);
                }
            }
            else if (type == ServiceRecord && length >= 6)
            {
                ports[name] = ReadNumber(packet, data + 4);
            }
        }

        return
        [
            .. instances.Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxHosts).Select(instance =>
            {
                var port = ports.TryGetValue(instance, out var stated) && stated is > 0 and < 65535 ? stated : HostAddress.DefaultPort;
                var address = HostAddress.From(sender, port);
                return address is null ? null : new DiscoveredHost(Names.Shown(instance[..^(Service.Length + 1)]), address);
            }).OfType<DiscoveredHost>(),
        ];
    }

    private static int ReadNumber(byte[] packet, int offset) => BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(offset, 2));

    // A name is a run of labels; a label may point back to an earlier place. Jumps are counted, so that
    // a packet that points in a circle ends.
    private static bool TryReadName(byte[] packet, ref int offset, out string name)
    {
        var labels = new List<string>();
        var at = offset;
        int? next = null;
        var jumps = 0;
        name = string.Empty;
        while (at < packet.Length)
        {
            int length = packet[at];
            if (length == 0)
            {
                offset = next ?? at + 1;
                name = string.Join('.', labels);
                return true;
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (at + 1 >= packet.Length || ++jumps > 16)
                {
                    return false;
                }

                next ??= at + 2;
                at = ((length & 0x3F) << 8) | packet[at + 1];
                continue;
            }

            if (length > 63 || at + 1 + length > packet.Length || labels.Count > 32)
            {
                return false;
            }

            labels.Add(Encoding.UTF8.GetString(packet, at + 1, length));
            at += 1 + length;
        }

        return false;
    }

    // The question goes out on every network this computer is in; for a single computer, as in a test, on one.
    private IEnumerable<IPAddress> LocalAddresses()
    {
        if (IPAddress.IsLoopback(_target.Address))
        {
            return [IPAddress.Loopback];
        }

        try
        {
            return
            [
                .. NetworkInterface.GetAllNetworkInterfaces()
                    .Where(card => card.OperationalStatus == OperationalStatus.Up && card.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(card => card.GetIPProperties().UnicastAddresses)
                    .Select(unicast => unicast.Address)
                    .Where(address => address.AddressFamily == AddressFamily.InterNetwork)
                    .Take(8),
            ];
        }
        catch (NetworkInformationException)
        {
            return [IPAddress.Any];
        }
    }

    private async Task<IReadOnlyList<DiscoveredHost>> AskAsync(IPAddress local, CancellationToken cancellationToken)
    {
        var found = new List<DiscoveredHost>();
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Bind(new IPEndPoint(local, 0));
            if (!IPAddress.IsLoopback(local) && !local.Equals(IPAddress.Any))
            {
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            }

            await socket.SendToAsync(Query(), SocketFlags.None, _target, cancellationToken);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(_wait);
            var buffer = new byte[9000];
            while (found.Count < MaxHosts)
            {
                var answer = await socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), deadline.Token);
                found.AddRange(ParseAnswer(buffer[..answer.ReceivedBytes], ((IPEndPoint)answer.RemoteEndPoint).Address));
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The time to answer is over.
        }
        catch (SocketException)
        {
            // A network that cannot be asked has nothing to tell.
        }

        return found;
    }
}
