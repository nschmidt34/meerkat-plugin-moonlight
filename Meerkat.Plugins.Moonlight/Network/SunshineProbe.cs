using System.Globalization;
using System.Net.Http;
using System.Net.Sockets;
using System.Xml;
using System.Xml.Linq;
using Meerkat.Plugins.Moonlight.Hosts;

namespace Meerkat.Plugins.Moonlight.Network;

/// <summary>What a host says about itself to anybody who asks.</summary>
/// <param name="UniqueId">Tells installations apart: two systems on one computer are two of them.</param>
/// <param name="RunningAppId">The app that runs on it, or 0.</param>
public sealed record ServerInfo(string UniqueId, string Name, int RunningAppId);

public interface ISunshineProbe
{
    /// <summary>Null if nothing there answers as a host does.</summary>
    Task<ServerInfo?> AskAsync(HostAddress address, CancellationToken cancellationToken);
}

public sealed class SunshineProbe(TimeSpan? timeout = null) : ISunshineProbe, IDisposable
{
    private readonly HttpClient _client = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = timeout ?? TimeSpan.FromSeconds(2.5),
        MaxResponseContentBufferSize = 64 * 1024,
    };

    public async Task<ServerInfo?> AskAsync(HostAddress address, CancellationToken cancellationToken)
    {
        try
        {
            return Parse(await _client.GetStringAsync(address.ServerInfo, cancellationToken));
        }
        catch (Exception exception) when (exception is HttpRequestException or SocketException or IOException or UriFormatException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    public void Dispose() => _client.Dispose();

    public static ServerInfo? Parse(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(
                new StringReader(xml),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XDocument.Load(reader).Root;
            if (root?.Name.LocalName != "root" || root.Attribute("status_code")?.Value != "200")
            {
                return null;
            }

            var id = Names.Shown(root.Element("uniqueid")?.Value);
            if (id.Length == 0)
            {
                return null;
            }

            // As Moonlight does: the id of an app counts only while the state says it runs.
            var busy = root.Element("state")?.Value.EndsWith("_SERVER_BUSY", StringComparison.Ordinal) == true;
            var app = busy && int.TryParse(root.Element("currentgame")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var running)
                ? running
                : 0;
            return new ServerInfo(id, Names.Shown(root.Element("hostname")?.Value), app);
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
