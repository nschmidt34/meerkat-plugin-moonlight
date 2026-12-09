using System.Net;
using System.Net.Sockets;
using System.Text;
using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Network;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>Sunshine and the answers of the network are stand-ins on the loopback address.</summary>
public class NetworkTests
{
    private static string Info(string state, int app, string id = "A1B2", string name = "tower") =>
        $"""<?xml version="1.0" encoding="utf-8"?><root status_code="200"><hostname>{name}</hostname><uniqueid>{id}</uniqueid><PairStatus>0</PairStatus><currentgame>{app}</currentgame><state>{state}</state></root>""";

    [Fact]
    public async Task Probe_AsksSunshineForItsState()
    {
        await using var sunshine = new FakeSunshine("200 OK", Info("SUNSHINE_SERVER_BUSY", 42));
        using var probe = new SunshineProbe();

        var info = await probe.AskAsync(sunshine.Address, CancellationToken.None);

        Assert.Equal(new ServerInfo("A1B2", "tower", 42), info);
        Assert.StartsWith("GET /serverinfo?uniqueid=0123456789ABCDEF HTTP/1.1", sunshine.Request);
    }

    [Theory]
    [InlineData("200 OK", "<html><body>a router</body></html>")]
    [InlineData("200 OK", "not xml at all")]
    [InlineData("200 OK", """<!DOCTYPE root [<!ENTITY x "y">]><root status_code="200"><uniqueid>&x;</uniqueid></root>""")]
    [InlineData("200 OK", """<root status_code="401"><uniqueid>A</uniqueid></root>""")]
    [InlineData("200 OK", """<root status_code="200"><hostname>nameless</hostname></root>""")]
    [InlineData("404 Not Found", "")]
    [InlineData("302 Found\r\nLocation: http://127.0.0.1:1/", "")]
    public async Task Probe_TakesNothingElseForAHost(string status, string body)
    {
        await using var other = new FakeSunshine(status, body);
        using var probe = new SunshineProbe();

        Assert.Null(await probe.AskAsync(other.Address, CancellationToken.None));
    }

    [Fact]
    public async Task Probe_GivesUpOnAClosedPortOnTooMuchAndOnSilence()
    {
        using var probe = new SunshineProbe(TimeSpan.FromMilliseconds(500));
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        await using var huge = new FakeSunshine("200 OK", new string('x', 200_000));
        var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();

        Assert.Null(await probe.AskAsync(HostAddress.From(IPAddress.Loopback, port)!, CancellationToken.None));
        Assert.Null(await probe.AskAsync(huge.Address, CancellationToken.None));
        Assert.Null(await probe.AskAsync(HostAddress.From(IPAddress.Loopback, ((IPEndPoint)silent.LocalEndpoint).Port)!, CancellationToken.None));
        silent.Stop();
    }

    [Fact]
    public void ServerInfo_CountsTheAppOnlyWhileTheHostIsBusy()
    {
        Assert.Equal(0, SunshineProbe.Parse(Info("SUNSHINE_SERVER_FREE", 42))!.RunningAppId);
        Assert.Equal(42, SunshineProbe.Parse(Info("SUNSHINE_SERVER_BUSY", 42))!.RunningAppId);
    }

    [Fact]
    public async Task Discovery_AsksOnceAndReadsWhatAnswers()
    {
        using var responder = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var asked = Task.Run(async () =>
        {
            var question = await responder.ReceiveAsync();
            await responder.SendAsync(Answer("Office PC", 48089), question.RemoteEndPoint);
            return question.Buffer;
        });
        var discovery = new MdnsDiscovery((IPEndPoint)responder.Client.LocalEndPoint!, TimeSpan.FromMilliseconds(500));

        var found = await discovery.DiscoverAsync(CancellationToken.None);

        var host = Assert.Single(found);
        Assert.Equal(("Office PC", "127.0.0.1:48089"), (host.Name, host.Address.Text));
        Assert.Equal(MdnsDiscovery.Query(), await asked);
    }

    [Fact]
    public void Query_AsksForTheServiceOfSunshine()
    {
        var query = MdnsDiscovery.Query();

        Assert.Equal("\u0009_nvstream\u0004_tcp\u0005local\0", Encoding.ASCII.GetString(query[12..^4]));
        Assert.Equal([0, 12, 0x80, 1], query[^4..]);
    }

    [Fact]
    public void Answer_WithoutAPortMeansTheUsualOne()
    {
        var found = MdnsDiscovery.ParseAnswer(Answer("tower", port: null), IPAddress.Parse("192.168.1.20"));

        Assert.Equal("192.168.1.20", found.Single().Address.Text);
    }

    [Fact]
    public void Answer_ThatIsBrokenIsNoHost()
    {
        var sender = IPAddress.Parse("192.168.1.20");
        var whole = Answer("tower", 47989);

        // Cut off at every length, nothing throws.
        for (var length = 0; length < whole.Length; length++)
        {
            _ = MdnsDiscovery.ParseAnswer(whole[..length], sender);
        }

        // A name that points to itself ends, a question is no answer, and noise is nothing.
        Assert.Empty(MdnsDiscovery.ParseAnswer([0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 12, 0, 12, 0, 1, 0, 0, 0, 0, 0, 0], sender));
        Assert.Empty(MdnsDiscovery.ParseAnswer(MdnsDiscovery.Query(), sender));
        var noise = new byte[600];
        for (var seed = 0; seed < 2000; seed++)
        {
            new Random(seed).NextBytes(noise);
            noise[2] |= 0x80;
            _ = MdnsDiscovery.ParseAnswer(noise, sender);
        }
    }

    [Fact]
    public void Neighbors_AreReadFromTheKernelTable()
    {
        var table = NeighborTable.Parse(
        [
            "IP address       HW type     Flags       HW address            Mask     Device",
            "192.168.1.20     0x1         0x2         a0:b1:c2:d3:e4:f5     *        eth0",
            "192.168.1.21     0x1         0x0         00:00:00:00:00:00     *        eth0",
            "192.168.1.22     0x1         0x2         00:00:00:00:00:00     *        eth0",
            "junk",
        ]);

        Assert.Equal(("192.168.1.20", "A0:B1:C2:D3:E4:F5"), (table.Single().Key.ToString(), table.Single().Value));
        Assert.Null(NeighborTable.Normalize("a0:b1:c2"));
    }

    [Fact]
    public void Neighbors_AreReadFromTheTableOfWindows()
    {
        // GetIpNetTable: the number of entries, then per entry the interface, the length of the hardware
        // address, its 8 bytes, the IP address in network order and the type (3 dynamic, 4 static).
        var table = Windows(
            Row(7, 6, [0xA0, 0xB1, 0xC2, 0xD3, 0xE4, 0xF5], [192, 168, 1, 20], 3),
            Row(7, 6, [0x01, 0x02, 0x03, 0x04, 0x05, 0x06], [192, 168, 1, 21], 4),
            Row(7, 6, [0x01, 0x02, 0x03, 0x04, 0x05, 0x07], [192, 168, 1, 22], 2),
            Row(7, 6, [0x01, 0x02, 0x03, 0x04, 0x05, 0x08], [192, 168, 1, 23], 1),
            Row(7, 6, [0, 0, 0, 0, 0, 0], [192, 168, 1, 24], 3),
            Row(7, 0, [0, 0, 0, 0, 0, 0], [192, 168, 1, 25], 3),
            Row(7, 6, [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF], [192, 168, 1, 255], 4),
            Row(7, 6, [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF], [255, 255, 255, 255], 4),
            Row(7, 6, [0x01, 0x00, 0x5E, 0x00, 0x00, 0xFB], [224, 0, 0, 251], 4));

        var neighbors = NeighborTable.ParseWindows(table);

        Assert.Equal(
            [("192.168.1.20", "A0:B1:C2:D3:E4:F5"), ("192.168.1.21", "01:02:03:04:05:06")],
            neighbors.OrderBy(neighbor => neighbor.Key.ToString(), StringComparer.Ordinal).Select(neighbor => (neighbor.Key.ToString(), neighbor.Value)));
    }

    [Fact]
    public void Neighbors_AreNotInventedFromATableThatIsCutOffOrEmpty()
    {
        var table = Windows(Row(7, 6, [1, 2, 3, 4, 5, 6], [192, 168, 1, 20], 3));

        // It says 5 entries and has one.
        BitConverter.GetBytes(5u).CopyTo(table, 0);

        Assert.Single(NeighborTable.ParseWindows(table));
        Assert.Empty(NeighborTable.ParseWindows([]));
        Assert.Empty(NeighborTable.ParseWindows([1, 0, 0]));
        Assert.Empty(NeighborTable.ParseWindows(Windows()));
    }

    [Fact]
    public void Neighbors_AreReadFromThisComputer()
    {
        // Whatever this computer has talked to lately; nothing may be thrown, and what there is is well formed.
        var neighbors = new NeighborTable().Read();

        Assert.All(neighbors, neighbor => Assert.Equal(neighbor.Value, NeighborTable.Normalize(neighbor.Value)));
    }

    [Fact]
    public void Neighbors_AreReadFromAFileInTheFormatOfTheKernel()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(file,
            [
                "IP address       HW type     Flags       HW address            Mask     Device",
                "192.168.1.20     0x1         0x2         a0:b1:c2:d3:e4:f5     *        eth0",
            ]);

            Assert.Equal("A0:B1:C2:D3:E4:F5", new NeighborTable(file).Read().Single().Value);
            Assert.Empty(new NeighborTable(file + ".gone").Read());
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static byte[] Windows(params byte[][] rows) => [.. BitConverter.GetBytes((uint)rows.Length), .. rows.SelectMany(row => row)];

    private static byte[] Row(uint index, uint length, byte[] hardware, byte[] address, uint type) =>
        [.. BitConverter.GetBytes(index), .. BitConverter.GetBytes(length), .. hardware, 0, 0, .. address, .. BitConverter.GetBytes(type)];

    [Fact]
    public void SshConfiguration_NamesTheHost() =>
        Assert.Equal("192.168.1.20", AddressResolver.HostName("user me\nhostname 192.168.1.20\nport 22\n"));

    /// <summary>A response as a responder builds it: the instance, its service record and names that point back.</summary>
    private static byte[] Answer(string instance, int? port)
    {
        var packet = new List<byte> { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, (byte)(port is null ? 0 : 1) };
        var service = packet.Count;
        foreach (var label in MdnsDiscovery.Service.Split('.'))
        {
            packet.Add((byte)label.Length);
            packet.AddRange(Encoding.ASCII.GetBytes(label));
        }

        packet.Add(0);
        var name = Encoding.UTF8.GetBytes(instance);
        packet.AddRange([0, 12, 0, 1, 0, 0, 0, 120, 0, (byte)(name.Length + 3)]);
        var pointer = packet.Count;
        packet.Add((byte)name.Length);
        packet.AddRange(name);
        packet.AddRange([0xC0, (byte)service]);
        if (port is { } value)
        {
            packet.AddRange([0xC0, (byte)pointer, 0, 33, 0x80, 1, 0, 0, 0, 120, 0, 9, 0, 0, 0, 0, (byte)(value >> 8), (byte)value, 1, (byte)'h', 0]);
        }

        return [.. packet];
    }

    /// <summary>Answers every request on the loopback address with the same text.</summary>
    private sealed class FakeSunshine : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Task _serving;

        public FakeSunshine(string status, string body)
        {
            _listener.Start();
            _serving = ServeAsync($"HTTP/1.1 {status}\r\nContent-Type: text/xml\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}");
        }

        public HostAddress Address => HostAddress.From(IPAddress.Loopback, ((IPEndPoint)_listener.LocalEndpoint).Port)!;

        public string Request { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            await _serving;
        }

        private async Task ServeAsync(string response)
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var buffer = new byte[4096];
                    var read = await stream.ReadAsync(buffer);
                    Request = Encoding.ASCII.GetString(buffer, 0, read);
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(response));
                }
            }
            catch (Exception exception) when (exception is SocketException or IOException or InvalidOperationException)
            {
                // Stopped, or the asker had enough.
            }
        }
    }
}
