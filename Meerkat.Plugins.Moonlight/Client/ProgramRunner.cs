using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Meerkat.Plugins.Moonlight.Client;

public sealed record ProgramResult(int ExitCode, string Output, string Error, bool TimedOut = false);

/// <summary>A program that was started and goes its own way.</summary>
public interface IRunningProgram
{
    /// <summary>The number the system knows the process by.</summary>
    int Id { get; }

    /// <summary>Completes with the exit code once the program has ended.</summary>
    Task<int> Exited { get; }

    /// <summary>
    /// Asks the program to end, which lets it close what it has open: SIGTERM, or on Windows the close of its
    /// window. It may not end for that; <see cref="Kill"/> makes it.
    /// </summary>
    void Terminate();

    void Kill();
}

/// <summary>Starts programs, never through a shell: every argument arrives as it is.</summary>
public interface IProgramRunner
{
    /// <summary>Runs a program that ends by itself and collects what it says.</summary>
    /// <param name="program">The program to run.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="timeout">How long to wait for it to end; then it is killed and the result says <c>TimedOut</c>, with what it had said so far.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <param name="quietAfterOutput">
    /// For a program that prints its answer and then does not end (Moonlight on Windows does that for
    /// <c>list</c>): once it has said something and then said nothing for this long, it is killed and the result
    /// says <c>TimedOut</c>, with its output.
    /// </param>
    /// <param name="encoding">What the program writes in; null for UTF-8.</param>
    Task<ProgramResult> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken, TimeSpan? quietAfterOutput = null, Encoding? encoding = null);

    /// <summary>Starts a program with a window of its own, which goes on when Meerkat quits.</summary>
    /// <param name="program">The program to start.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="environment">Variables it gets besides those of Meerkat; one with the value null it does not get.</param>
    /// <exception cref="Win32Exception">The program could not be started.</exception>
    IRunningProgram Start(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?>? environment = null);
}

public sealed class ProgramRunner : IProgramRunner
{
    private const int MaxOutput = 256 * 1024;

    public async Task<ProgramResult> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken, TimeSpan? quietAfterOutput = null, Encoding? encoding = null)
    {
        var start = StartInfo(program, arguments);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.RedirectStandardInput = true;
        start.StandardOutputEncoding = encoding ?? Encoding.UTF8;
        start.StandardErrorEncoding = encoding ?? Encoding.UTF8;

        using var process = new Process { StartInfo = start };
        process.Start();
        process.StandardInput.Close();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancellation.CancelAfter(timeout);
        var output = new Collected();
        var error = new Collected();
        var reading = Task.WhenAll(
            ReadAsync(process.StandardOutput, output, cancellation.Token),
            ReadAsync(process.StandardError, error, cancellation.Token));
        try
        {
            var exited = process.WaitForExitAsync(cancellation.Token);
            if (quietAfterOutput is { } quiet)
            {
                while (!exited.IsCompleted)
                {
                    await Task.WhenAny(exited, Task.Delay(TimeSpan.FromMilliseconds(250), cancellation.Token)).ConfigureAwait(false);
                    if (!exited.IsCompleted && output.QuietFor() >= quiet)
                    {
                        Kill(process);
                        await reading.ConfigureAwait(false);
                        return new ProgramResult(-1, output.Text, error.Text, TimedOut: true);
                    }
                }
            }

            await exited.ConfigureAwait(false);
            await reading.ConfigureAwait(false);
            return new ProgramResult(process.ExitCode, output.Text, error.Text);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            cancellationToken.ThrowIfCancellationRequested();
            await reading.ConfigureAwait(false);
            return new ProgramResult(-1, output.Text, error.Text, TimedOut: true);
        }
    }

    public IRunningProgram Start(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?>? environment = null)
    {
        // Nothing is redirected: a pipe to Meerkat would end the stream once Meerkat has quit.
        var start = StartInfo(program, arguments);
        foreach (var (name, value) in environment ?? new Dictionary<string, string?>())
        {
            if (value is null)
            {
                start.Environment.Remove(name);
            }
            else
            {
                start.Environment[name] = value;
            }
        }

        var process = new Process { StartInfo = start };
        process.Start();
        return new Running(process);
    }

    private static ProcessStartInfo StartInfo(string program, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    // Read to the end, so that a talkative program is not held up, but only so much of it is kept. When the
    // wait is called off, what was read so far stays in the collection.
    private static async Task ReadAsync(StreamReader reader, Collected collected, CancellationToken cancellationToken)
    {
        var buffer = new char[4096];
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
            {
                collected.Add(buffer, read, MaxOutput);
            }
        }
        catch (OperationCanceledException)
        {
            // The caller reports what there is.
        }
        catch (ObjectDisposedException)
        {
            // The process was killed and its pipe closed.
        }
        catch (IOException)
        {
            // Likewise.
        }
    }

    /// <summary>The text a program has printed so far, and when it last printed.</summary>
    private sealed class Collected
    {
        private readonly StringBuilder _text = new();
        private readonly object _lock = new();
        private long _lastTicks;

        public string Text
        {
            get
            {
                lock (_lock)
                {
                    return _text.ToString();
                }
            }
        }

        public void Add(char[] buffer, int count, int limit)
        {
            lock (_lock)
            {
                _text.Append(buffer, 0, Math.Min(count, Math.Max(0, limit - _text.Length)));
                _lastTicks = Environment.TickCount64;
            }
        }

        /// <summary>How long nothing came in; zero as long as nothing has come in at all.</summary>
        public TimeSpan QuietFor()
        {
            lock (_lock)
            {
                return _lastTicks == 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Environment.TickCount64 - _lastTicks);
            }
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // It ended in the meantime.
        }
    }

    private const int SigTerm = 15;

    [DllImport("libc", EntryPoint = "kill")]
    private static extern int SendSignal(int processId, int signal);

    private sealed class Running : IRunningProgram
    {
        private readonly Process _process;

        public Running(Process process)
        {
            _process = process;
            Id = process.Id;
            Exited = WaitAsync();
        }

        public int Id { get; }

        public Task<int> Exited { get; }

        public void Terminate()
        {
            // Not once the end was seen: the number may be that of another process by then.
            if (Exited.IsCompleted)
            {
                return;
            }

            try
            {
                if (OperatingSystem.IsWindows())
                {
                    // What the close button of its window does. A program without a window is not asked: Windows
                    // has no signal for it, and Kill is what is left.
                    _process.Refresh();
                    _ = _process.CloseMainWindow();
                }
                else if (!_process.HasExited)
                {
                    _ = SendSignal(Id, SigTerm);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
                // It ended in the meantime.
            }
        }

        public void Kill()
        {
            if (!Exited.IsCompleted)
            {
                ProgramRunner.Kill(_process);
            }
        }

        private async Task<int> WaitAsync()
        {
            await _process.WaitForExitAsync().ConfigureAwait(false);
            var code = _process.ExitCode;
            _process.Dispose();
            return code;
        }
    }
}
