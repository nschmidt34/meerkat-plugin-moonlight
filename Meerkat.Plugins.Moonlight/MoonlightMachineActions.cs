using Meerkat.Abstractions;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Hosts;

namespace Meerkat.Plugins.Moonlight;

/// <summary>"Stream …" for a machine that is a host, shown by widgets that show machines.</summary>
public static class MoonlightMachineActions
{
    public const string StreamId = "stream";

    public static IReadOnlyList<WidgetMachineAction> For(WidgetMachine machine, HostMonitor monitor, MoonlightController controller, IOverlayCommands commands)
    {
        // What the host itself says counts: after another system was started, the machine may be a host
        // that answers under another address while whoever asks sees the machine as offline.
        if (!controller.IsAvailable || HostOf(machine.Id, monitor) is not { IsOnline: true, Paired: not false, NeedsConsent: false } host)
        {
            return [];
        }

        var key = host.Key;
        return
        [
            new WidgetMachineAction
            {
                Id = StreamId,
                Title = "Stream …",
                SearchTitle = "Stream from a server",

                // The machine does not answer the one who asks, yet it is a host right now, as after another
                // system was started on it: then streaming is what its card can still offer.
                ShowOnOfflineCard = !machine.IsOnline,
                Chooser = new WidgetMachineChooser
                {
                    LoadingText = "Loading the apps …",
                    ChooseText = "Stream",
                    Load = cancellationToken => ChoicesAsync(key, monitor, controller, cancellationToken),
                },
                RunningText = choice => $"Starting Moonlight for {choice?.Title} …",
                Run = (choice, _) => Task.FromResult(Start(key, choice, controller, commands)),
            },
        ];
    }

    private static WidgetActionResult Start(string key, WidgetMachineChoice? choice, MoonlightController controller, IOverlayCommands commands)
    {
        if (choice is null)
        {
            return WidgetActionResult.Failure("No app was chosen.");
        }

        if (controller.StartStream(key, choice.Id) is { } problem)
        {
            return WidgetActionResult.Failure(problem);
        }

        // A picture in the tab is to be seen there.
        if (controller.Picture is not null)
        {
            commands.ShowWidget(MoonlightWidget.WidgetId);
        }

        return WidgetActionResult.Success($"Moonlight is streaming {choice.Title}.");
    }

    private static HostEntry? HostOf(string machineId, HostMonitor monitor) => monitor.Entries.FirstOrDefault(entry => entry.MachineId == machineId);

    private static async Task<WidgetMachineChoices> ChoicesAsync(string key, HostMonitor monitor, MoonlightController controller, CancellationToken cancellationToken)
    {
        var apps = await controller.LoadAppsAsync(key, cancellationToken);
        if (apps.Outcome != AppListOutcome.Listed)
        {
            return new WidgetMachineChoices(
                apps.Outcome == AppListOutcome.NotPaired ? "Not paired yet. Pair it on the Moonlight tab." : "The apps could not be loaded.",
                [])
            {
                Details = apps.Problem,
            };
        }

        var host = monitor.Find(key);
        return new WidgetMachineChoices(
            apps.Apps.Count == 0 ? "The host offers no apps."
                : host is { IsBusy: true } ? $"{host.RunningApp ?? "An app"} runs there. Moonlight asks before it ends it for another app."
                : "Which app do you want to stream?",
            [.. apps.Apps.Select(app => new WidgetMachineChoice(app.Name, app.Name, app.Id == host?.RunningAppId ? "running" : null))]);
    }
}
