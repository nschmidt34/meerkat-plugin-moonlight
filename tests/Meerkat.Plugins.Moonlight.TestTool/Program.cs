using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text;

// A stand-in for Moonlight and for a few other programs, for the tests that start real processes. It is
// the same on every system, instead of sh, head, tr, env and sleep, which are not on every system. A test
// copies it under the name of the program it stands for ("moonlight"); what it was given is written down
// next to it, in "<program>.arguments", and with "stream" also its environment in "<program>.environment".
var program = Environment.ProcessPath!;
switch (args.FirstOrDefault())
{
    case "sleep":
        // Not a command of Moonlight: a program that lives for a while. Used by "leave".
        Thread.Sleep(TimeSpan.FromSeconds(double.Parse(args[1], CultureInfo.InvariantCulture)));
        return 0;
    case "children":
        // Not a command of Moonlight: starts a program of its own kind and waits for it, to have a tree.
        using (var child = Process.Start(new ProcessStartInfo(program, ["sleep", "30"]) { UseShellExecute = false })!)
        {
            Console.Out.Write($"{child.Id}\n");
            Console.Out.Flush();
            child.WaitForExit();
        }

        return 0;
}

File.AppendAllLines(program + ".arguments", args);
switch (args)
{
    case ["list", "paired", ..]:
        Console.Out.Write("Name, ID, HDR Support, App Collection Game, Hidden, Direct Launch, Boxart URL\n");
        Console.Out.Write("\"Desktop\",1,false,false,false,false,\"file:/a.png\"\n");
        return 0;
    case ["list", "slow", ..] or ["pair", ..]:
        Thread.Sleep(TimeSpan.FromSeconds(30));
        return 0;
    case ["list", "chatty", ..]:
        // So much on both streams that a program that is not read as it talks would stand still.
        var stdout = Task.Run(() => Talk(Console.OpenStandardOutput(), (byte)'a'));
        var stderr = Task.Run(() => Talk(Console.OpenStandardError(), (byte)'b'));
        Task.WaitAll(stdout, stderr);
        return 0;
    case ["list", var host, ..]:
        Console.Error.Write($"Computer {host} has not been paired.\n");
        return 255;
    case ["stream", ..]:
        File.WriteAllLines(
            program + ".environment",
            Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().Select(entry => $"{entry.Key}={entry.Value}"),
            Encoding.UTF8);
        return 3;
    default:
        return 0;
}

static void Talk(Stream stream, byte letter)
{
    var chunk = new byte[10_000];
    Array.Fill(chunk, letter);
    for (var sent = 0; sent < 2_000_000; sent += chunk.Length)
    {
        stream.Write(chunk);
    }
}
