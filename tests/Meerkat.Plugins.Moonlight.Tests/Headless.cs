using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Meerkat.Plugins.Moonlight.Tests;

public sealed class TestApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        var theme = new Uri("avares://Meerkat.Abstractions/Themes/OverlayTheme.axaml");
        Styles.Add(new StyleInclude(theme) { Source = theme });
    }

    // Found by HeadlessUnitTestSession through reflection.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Runs a test on the UI thread of an application of its own and fails it on a broken binding.</summary>
internal static class Headless
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    public static Task Run(Func<Task> test) => Session.Dispatch(
        async () =>
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var log = new BindingLog();
            Logger.Sink = log;
            await test();
            Assert.Empty(log.Warnings);
            return true;
        },
        CancellationToken.None);

    public static Task Run(Action test) => Run(() =>
    {
        test();
        return Task.CompletedTask;
    });

    public static Window Show(Control view, double width = 640, double height = 900)
    {
        var window = new Window { Content = view, Width = width, Height = height };
        window.Show();
        Settle();
        return window;
    }

    public static void Settle() => Dispatcher.UIThread.RunJobs();

    /// <summary>Waits for something that happens by itself.</summary>
    public static async Task Until(Func<bool> condition, string what = "the condition")
    {
        for (var attempt = 0; attempt < 500; attempt++)
        {
            Settle();
            if (condition())
            {
                Settle();
                return;
            }

            await Task.Delay(10);
        }

        Assert.Fail($"Waited in vain for {what}.");
    }

    public static IEnumerable<T> All<T>(this Visual root)
        where T : Visual => root.GetVisualDescendants().OfType<T>();

    /// <summary>The only element of the type that carries the style class.</summary>
    public static T Classed<T>(this Visual root, string name)
        where T : Control => root.All<T>().Single(element => element.Classes.Contains(name));

    public static Button ButtonWith(this Visual root, string content) =>
        root.All<Button>().Single(button => button.IsEffectivelyVisible && button.Content as string == content);

    public static Point Middle(this Window window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
        ?? throw new InvalidOperationException("The control is not in the window.");

    public static void Click(this Window window, Control control)
    {
        Settle();
        window.ClickAt(window.Middle(control));
    }

    public static void ClickAt(this Window window, Point point)
    {
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Settle();
    }

    private sealed class BindingLog : ILogSink
    {
        public List<string> Warnings { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area == LogArea.Binding;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            Log(level, area, source, messageTemplate, []);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
        {
            if (IsEnabled(level, area))
            {
                Warnings.Add($"{source?.GetType().Name}: {messageTemplate} [{string.Join(", ", propertyValues)}]");
            }
        }
    }
}
