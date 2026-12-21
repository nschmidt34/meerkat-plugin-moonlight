# Notes for coding assistants

This project is a plugin for [Meerkat](https://github.com/dominique-boerner/meerkat) 2.x on Linux and Windows,
from one code base: no `#if`; where the systems differ, `OperatingSystem.IsWindows()` decides at run time.
Meerkat loads the assembly from its plugins folder; every public class in it that implements `IOverlayWidget`
becomes a widget. The contracts come as the packages `DominiqueBoerner.Meerkat.*` from nuget.org, or from the source tree named by `MeerkatSource`;
read their types instead of guessing them, and `docs/building-widgets.md` of Meerkat for how they are meant
to be used. See [README.md](README.md) for building and installing.
`Meerkat.Plugins.Moonlight/Meerkat.Plugins.Moonlight.xml` is what the plugin says about itself and its entry
in the registry of Meerkat: keep it true. `Version` in the project is what a release tag `v…` has to name,
see `.github/workflows/release.yml`.

## Commands

- `dotnet test Meerkat.Plugins.Moonlight.slnx -c Release` runs the tests, on Linux and on Windows. They need
  no display and no Moonlight; the programs and hosts in them are made up, on the loopback address. Where a
  test starts a program it is `tests/Meerkat.Plugins.Moonlight.TestTool`, never sh or another program of
  one system. `XServerTests` also need a virtual X server and `MOONLIGHT_STAND_IN`; see
  [README.md](README.md). Run them after any change
  under `Embedding/`.
- `dotnet build Meerkat.Plugins.Moonlight/Meerkat.Plugins.Moonlight.csproj -c Release -t:InstallPlugin`
  installs the plugin for the user. Do not run it, and do not end Meerkat, without being asked.

## Rules

- Never stream from, pair with or quit anything on a real host while developing.
- Run Moonlight by itself only for a host the user named or allowed (`HostEntry.NeedsConsent`); an
  announcement or an answer of a host is not enough.
- Never read or log the configuration of Moonlight: it holds the private key of the client.
- The password of Sunshine's web page is never asked for or stored.
- Start programs without a shell, and only with host and app names that passed `HostAddress` and `Names`.
  On Windows that means programs (`.exe`), not scripts: cmd.exe would read the arguments once more.
- The picture in the tab is Linux and X11 only (`Embedding/XcbWindowServer.cs` returns nothing elsewhere).
  Where there is no window server the stream has to go on in a window of Moonlight's own, as a setting does.
- Ending the app on a host keeps its confirmation.
- Other plugins ask for the machine actions by their ids (`stream`, `stream-window`): do not change them or
  what they do. `stream-window` never takes the picture into the tab and never chooses a tab.
- Pass only options that `moonlight stream --help` lists.
- Do not change the id of the widget (`moonlight`) or what its settings mean.
- The window of a stream held in the panel must be given back before anything around it is destroyed:
  X destroys the windows inside a window with it. Keep the holder, never destroy it.
- Draw nothing over the picture in the tab: the window of another program covers it.
- Ask X through XCB (`Embedding/XcbWindowServer.cs`), not Xlib: its error handler belongs to Meerkat, and
  windows of other programs vanish at any moment.
- Meerkat creates the widget with the services of its shell: keep one public constructor that asks for
  those only.
- Meerkat brings the contracts, Avalonia and the toolkit; they are built against, not copied. Keep the
  output to what the plugin alone needs, and keep it the same for the same sources. Never write into the folder
  of the plugin.
