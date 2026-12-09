using System.Globalization;
using System.Runtime.InteropServices;

namespace Meerkat.Plugins.Moonlight.Embedding;

/// <summary>What is known about the processes of this computer.</summary>
public interface IProcessTree
{
    /// <summary>The process that started this one; null if there is no such process.</summary>
    int? ParentOf(int processId);

    string? NameOf(int processId);
}

/// <summary>
/// Reads <c>/proc</c> on Linux and on Windows the list of processes that the system keeps (the one Task
/// Manager shows). The number of a parent that has ended may belong to another process by now; the finder
/// only follows it a few steps and looks for the one process it started.
/// </summary>
public sealed class ProcessTree : IProcessTree
{
    public int? ParentOf(int processId) => OperatingSystem.IsWindows()
        ? Snapshot.Find(processId)?.Parent
        : ParentFromStat(ReadProc(processId, "stat"));

    public string? NameOf(int processId) => OperatingSystem.IsWindows()
        ? Snapshot.Find(processId)?.Name
        : ReadProc(processId, "comm")?.Trim();

    /// <summary>The parent in what <c>/proc/&lt;pid&gt;/stat</c> says: "pid (name) state ppid …"; the name may hold spaces and brackets of its own.</summary>
    internal static int? ParentFromStat(string? stat) =>
        stat is not null
        && stat[(stat.LastIndexOf(')') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries) is [_, var parent, ..]
        && int.TryParse(parent, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    private static string? ReadProc(int processId, string file)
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

    private static class Snapshot
    {
        private const uint SnapProcess = 0x2;
        private static readonly nint InvalidHandle = -1;

        /// <summary>The parent and the file name of the program ("Moonlight.exe") of a running process.</summary>
        public static (int Parent, string Name)? Find(int processId)
        {
            var snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
            if (snapshot == InvalidHandle)
            {
                return null;
            }

            try
            {
                var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
                for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
                {
                    if (entry.ProcessId == (uint)processId)
                    {
                        return ((int)entry.ParentProcessId, entry.ExeFile);
                    }
                }

                return null;
            }
            finally
            {
                _ = CloseHandle(snapshot);
            }
        }

        // PROCESSENTRY32W
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ProcessEntry
        {
            public uint Size;
            public uint Usage;
            public uint ProcessId;
            public nuint DefaultHeapId;
            public uint ModuleId;
            public uint Threads;
            public uint ParentProcessId;
            public int PriorityClassBase;
            public uint Flags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string ExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

        [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Process32First(nint snapshot, ref ProcessEntry entry);

        [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Process32Next(nint snapshot, ref ProcessEntry entry);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(nint handle);
    }
}
