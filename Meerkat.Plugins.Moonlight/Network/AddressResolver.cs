using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Hosts;

namespace Meerkat.Plugins.Moonlight.Network;

/// <summary>Finds where a name leads.</summary>
public interface IAddressResolver
{
    /// <summary>The IP addresses of the name, empty if it has none.</summary>
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);

    /// <summary>The host name an alias of <c>~/.ssh/config</c> stands for, or null.</summary>
    Task<string?> SshHostNameAsync(string alias, CancellationToken cancellationToken);
}

public sealed class AddressResolver(IProgramRunner runner) : IAddressResolver
{
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out var address))
        {
            return [address];
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            return await Dns.GetHostAddressesAsync(host, deadline.Token);
        }
        catch (Exception exception) when (exception is SocketException or ArgumentException)
        {
            return [];
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return [];
        }
    }

    // "ssh -G" only prints what ssh would do; it connects to nothing.
    public async Task<string?> SshHostNameAsync(string alias, CancellationToken cancellationToken)
    {
        if (HostAddress.TryParse(alias) is null)
        {
            return null;
        }

        try
        {
            var result = await runner.RunAsync("ssh", ["-G", "--", alias], TimeSpan.FromSeconds(5), cancellationToken);
            return result.ExitCode == 0 ? HostName(result.Output) : null;
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            return null;
        }
    }

    public static string? HostName(string sshConfiguration) => sshConfiguration
        .Split('\n')
        .Where(line => line.StartsWith("hostname ", StringComparison.Ordinal))
        .Select(line => line["hostname ".Length..].Trim())
        .FirstOrDefault();
}
