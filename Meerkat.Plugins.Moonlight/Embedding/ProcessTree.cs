using System.Globalization;

namespace Meerkat.Plugins.Moonlight.Embedding;

/// <summary>What is known about the processes of this computer.</summary>
public interface IProcessTree
{
    /// <summary>The process that started this one; null if there is no such process.</summary>
    int? ParentOf(int processId);

    string? NameOf(int processId);
}

public sealed class ProcessTree : IProcessTree
{
    public int? ParentOf(int processId) =>
        // "pid (name) state ppid …"; the name may hold spaces and brackets of its own.
        Read(processId, "stat") is { } stat
        && stat[(stat.LastIndexOf(')') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries) is [_, var parent, ..]
        && int.TryParse(parent, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    public string? NameOf(int processId) => Read(processId, "comm")?.Trim();

    private static string? Read(int processId, string file)
    {
        try
        {
            return File.ReadAllText($"/proc/{processId.ToString(CultureInfo.InvariantCulture)}/{file}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
