# Meerkat.Plugins.Moonlight

The widget "Moonlight" (id `moonlight`) for [Meerkat](https://github.com/dominique-boerner/meerkat), loaded as
a plugin. It streams from [Sunshine](https://github.com/LizardByte/Sunshine) hosts in the local network with
the [Moonlight](https://github.com/moonlight-stream/moonlight-qt) client installed on this computer.

This is an independent project. It is not affiliated with or endorsed by the Moonlight project, LizardByte
(Sunshine) or the Meerkat project. It contains no code of Moonlight or Sunshine; both are installed
separately. Product names belong to their owners.

## What it does

- Its tab lists the hosts: whether they answer, their address, whether Moonlight is paired with them and
  which app is running.
- Moonlight is not asked about a host you did not name until you allow it, see
  [Which hosts Moonlight is asked about](#which-hosts-moonlight-is-asked-about).
- **Pair** shows a PIN to enter on Sunshine's web page (a button opens it) and says whether pairing
  worked. The widget never asks for the password of that page.
- **Apps** lists what a host offers; **Stream** starts Moonlight with an app. **Quit** ends the running app
  on the host, after a confirmation.
- The picture of a stream is shown **in the tab**, with video, mouse and keyboard; or, if you prefer, in a
  window of Moonlight's own. See [The picture in the tab](#the-picture-in-the-tab).
- Where the picture is shown, resolution, frame rate, bitrate, video codec, display mode and "quit app
  after" can be set for all hosts and per host. What is left unset of the stream settings is whatever
  Moonlight is set to; the picture is shown in the tab.
- While it is switched on, the Server widget offers "Stream …" for a machine that is a paired or not yet
  checked host: in the menu of its card, as "Stream from a server" in the action search, and on the card
  itself while the machine does not answer over SSH but Sunshine does.
  This needs a Meerkat whose Server widget shows it, see [Requirements](#requirements).
- For such a host it also offers "Stream in a window …", to Meerkat and to other plugins (action
  `stream-window`): the same choice of apps, but the picture stays out of the tab, whatever the settings say,
  and no tab is chosen. It is a window rather than the whole screen, so that whoever asked can show it where
  it likes; the System Landscape plugin lays it over the cinema screen of its map. Where "quit app after" is
  set for the host, it asks first.
- A status chip shows while a stream started by the widget runs. There are no alerts: a host that is off
  is nothing to report.

## What it can change

**On a host**, through Moonlight:

- **Stream** starts the chosen app there (a desktop, a game launcher, a program) and gives this computer
  control of it: keys and mouse over the picture go to the host. "Stream …" in the menu of a machine does the
  same once you chose an app, without a further question. So does "Stream in a window …", unless the app is
  set to end with the stream.
- **Quit** ends the app that runs on the host, whoever is using it; unsaved work there is lost. It asks first.
  With "quit app after" set, the app also ends when the stream ends; **Disconnect** then asks first.
- **Pair**, once you entered the PIN in Sunshine, lets this computer connect to that host from then on. The
  widget cannot take that back; do it in Sunshine.
- Moonlight may send a Wake-on-LAN packet to a host it knows, which can switch that computer on.

**On this computer:**

- It starts Moonlight (`list`, `pair`, `stream`, `quit`). `moonlight list` runs **by itself**, once for a
  host that answers while the tab is shown and was never asked about, but only where you named its address or
  allowed it, see [Which hosts Moonlight is asked about](#which-hosts-moonlight-is-asked-about).
- On Linux with an X server it moves the window of the stream into Meerkat's panel and back (X11), and
  starts Moonlight as an X11 program for that. On Windows the stream is in a window of Moonlight's own.
- **Disconnect** closes the Moonlight window of the stream; if Moonlight does not end, it is sent a
  termination signal (on Windows it is asked by closing its window only) and after that killed. **Cancel** while pairing kills the pairing Moonlight.
- It writes its settings into the settings file of Meerkat, see [What is stored](#what-is-stored).
- It runs `ssh -G <alias>` for a shared machine whose address no name service knows. That connects nowhere,
  but `ssh` evaluates your SSH configuration, including any `Match exec` command in it.

**On the network:** it sends a multicast DNS question on each IPv4 network of this computer and asks the hosts
for `serverinfo` over plain, unauthenticated HTTP, every 8 or 45 seconds. Any device in the network can
announce itself as a host and then shows up in the list. Use it in networks you trust.

## Moonlight's keys and files

Moonlight keeps the private key of this client in its configuration file (`Moonlight.conf`). **The plugin does
not open, read, copy, change or log that file**, nor any other file of Moonlight. It only checks that the
Moonlight program exists, and reads what `moonlight list --csv` prints (app names and ids) and, where that
fails, its error message. Keys and certificates stay with Moonlight.

Besides that it reads `/proc/<pid>/stat` and `/proc/<pid>/comm` (to find the window that belongs to the
stream) and `/proc/net/arp` (hardware addresses of neighbours, see
[A computer with two systems](#a-computer-with-two-systems)). On Windows it asks the system for the same
through its list of processes (the one Task Manager shows) and the ARP table of its IP Helper (IPv4 only,
what `arp -a` shows), with no helper program.

## Requirements

- **Meerkat 2.0.0 or later** (widget contracts 2.x); an earlier Meerkat does not load this plugin. The downloads of
  Meerkat are for Windows; on Linux it is built from source, see [Install](#install).
- **Linux or Windows**, from one build. Where the systems differ the plugin asks at run time: it looks for
  Moonlight where the packages of that system put it and reads the process list and the neighbour table in the
  way of that system. Only the picture in the tab is Linux and X11 only; on Windows every stream is shown in a
  window of Moonlight's own, which the settings say. Meerkat on another system (macOS) loads the plugin
  as well, but it is not meant for it and was not looked at there.
- **For what it offers on the Server tab, a Meerkat that shows it.** The plugin hands its actions for a machine to
  Meerkat through the contracts 2.0, but the Server widget of Meerkat 2.0.0 does not show them yet. *Stream …* on
  the Server tab, on the card of a machine and in the action search appear only with a Meerkat whose Server widget
  does ([issue #46](https://github.com/dominique-boerner/meerkat/issues/46), [pull request
  #60](https://github.com/dominique-boerner/meerkat/pull/60), not merged when this was written). The plugin's own
  tab works without that.
- The .NET 10 SDK.
- On this computer:
  - Moonlight, written against 6.2.0. It is looked for as `moonlight` or `moonlight-qt` in `PATH`, as the
    snap and as the flatpak on Linux, and on Windows as `moonlight.exe` or `moonlight-qt.exe` in `PATH` and as
    `Moonlight.exe` in the folder `Moonlight Game Streaming` of the program files; the settings take a full
    path instead. On Windows only a program is started, never a script (`.cmd`, `.bat`): cmd.exe would read its
    arguments once more, and that is a shell.
  - For the picture in the tab (Linux only), Meerkat on an X server or XWayland, with `libxcb` and
    `libxcb-xfixes`.
  - `ssh` (OpenSSH client), only to follow aliases of your SSH configuration.
  - A web browser for Sunshine's PIN page.
- On the hosts: Sunshine. Nothing else has to be installed there, and no service is added anywhere.
- The Server widget of Meerkat, only for "Stream …" and "Stream in a window …" on a machine.

## Build

The contracts of Meerkat come as packages from nuget.org, so this repository is all it takes:

```sh
git clone https://github.com/nschmidt34/meerkat-plugin-moonlight.git
cd meerkat-plugin-moonlight
dotnet test Meerkat.Plugins.Moonlight.slnx -c Release
```

To build against a source tree of Meerkat instead, give `-p:MeerkatSource=/full/path/to/meerkat`, or put a file
`Local.props` next to this README (kept out of git):

```xml
<Project>
  <PropertyGroup>
    <MeerkatSource>/full/path/to/meerkat</MeerkatSource>
  </PropertyGroup>
</Project>
```

## Install

Meerkat itself, if you do not run it yet (the SDK it asks for is 10.0.404 or later):

```sh
git clone --branch v2.0.0 https://github.com/dominique-boerner/meerkat.git
dotnet publish meerkat/src/Meerkat.App -c Release -o ~/meerkat-app
~/meerkat-app/Meerkat
```

Then quit Meerkat (its tray menu, or `~/meerkat-app/Meerkat quit`), install the plugin from the folder of this
repository, and start Meerkat again:

```sh
dotnet build Meerkat.Plugins.Moonlight/Meerkat.Plugins.Moonlight.csproj -c Release -t:InstallPlugin
```

This replaces the folder `~/.local/share/Meerkat/plugins/Meerkat.Plugins.Moonlight` (below `$XDG_DATA_HOME` where that
is set), on Windows the folder `%LOCALAPPDATA%\Meerkat\plugins\Meerkat.Plugins.Moonlight`, or the folder of that
name below `-p:PluginsDirectory=…`. To remove the plugin, delete the folder.

**No approval step.** Meerkat loads plugins from that folder **without asking**.

A plugin runs inside Meerkat with all your rights, and Meerkat's secret store does not separate plugins from
each other. Read the code, or trust whoever you got it from.

## The picture in the tab

**Linux only.** On by default where Meerkat runs on an X server, which it does on a Wayland desktop too
(XWayland). On Windows there is no such view yet: the stream is always shown in a window of Moonlight's own,
the settings say so, and nothing else is different. Choose
*In a window of its own* under *Picture* in the settings, for all hosts or one, to have it as before.

- The picture keeps its shape and is as large as the panel allows; drag the edge of the panel to make it
  larger. The list of hosts stays below it.
- **Pop out** gives the stream a window of its own, **Back into the tab** takes it in again. **Disconnect**
  ends the stream the way closing Moonlight's window does; the app goes on on the host. Where the stream is
  set to quit the app, Disconnect asks first.
- With another tab chosen or the panel closed the stream goes on, unseen and with its sound.
- **Keyboard:** keys reach the stream while the panel has the keyboard and the pointer is over the picture.
  Beside the picture they reach Meerkat, so Escape closes the panel there and goes to the host over the
  picture. Moonlight's own shortcuts work over the picture, such as Ctrl+Alt+Shift+Q to end the stream.
  Its full screen shortcut is of no use inside the tab: pop out first.
- A host allows one stream at a time (error 503). Moonlight says so in a window of its own; the tab says
  what it can mean when no picture comes.

How it is done: Moonlight is started as an X11 program (`SDL_VIDEODRIVER`, `SDL_VIDEO_DRIVER`,
`QT_QPA_PLATFORM`, no `WAYLAND_DISPLAY`) with `--display-mode windowed --absolute-mouse`, so the display
mode setting is not used for such a stream. The window called "NAME - Moonlight" of the process that was
started is then moved into the panel. It appears on the desktop for a second before. If that does not work,
the stream stays in a window of its own and the tab says so.

When the widget is switched off or Meerkat quits, also by a signal, the window is given back first and the
stream goes on in it. Should Meerkat be killed outright, the X server puts the window back (its
"save set"). An automated test covers this with a stand-in on a virtual X server; it was not tried with a real
stream, and it depends on the order in which the server notices that Meerkat is gone, so it is not certain.

A window of another program lies over whatever Meerkat draws at the same place and does not move with its
animations. So nothing is drawn over the picture, and it is shown only once the panel has slid in, and
hidden before it slides out.

Moonlight does not see its window inside the panel as having the
keyboard focus in the way a window on the desktop has it, so settings of Moonlight that depend on that
(gamepad input in the background, muting without focus) may behave differently in the tab.

## Which hosts are listed

- Hosts that announce themselves in the local network (`_nvstream._tcp`, as Sunshine does). The widget
  asks with one multicast DNS question of its own; it needs no Avahi or other service on this computer. A
  firewall that drops the answers hides them.
- Machines of the shared *Machines* page that are ticked as hosts in the settings of the widget. An alias
  from the SSH configuration is followed to its host name.
- Hosts added by name or address in the settings of the widget, with `:port` where Sunshine does not use
  47989.

Whether a host is on and what it runs is read from Sunshine's `serverinfo` page, which needs no pairing.
Hosts are asked every 8 seconds while the tab is looked at and every 45 seconds otherwise.

## Which hosts Moonlight is asked about

Anything in the network can announce itself as a host. So before Moonlight is run for one, the widget wants
to hear it from you:

- **No click is needed** where the host answers at an address you gave: one of a host added in the settings,
  or of a machine ticked there (its own address, the name an SSH alias stands for, or one of its *Further
  addresses*), with the same port.
- **No click is needed** where Moonlight already said whether the installation is paired. That answer is
  stored and shown; Moonlight is not asked again by itself.
- **Otherwise** the card says "Moonlight not asked yet" and has one button, *Ask Moonlight about it*. Until
  you press it, Moonlight is not run for that host, and nothing is offered for it in the menu of a machine.
  This also holds for a machine that is only recognised by its hardware address, or that you did not tick.

Your consent is stored for the host as it was then: the id its Sunshine gives, the address and port it
answered at, and the hardware address behind that, where this computer knows it. If one of the three differs
later, you are asked again. *Forget* drops it, which is offered for some hosts while they are off;
otherwise remove the entry under `Allowed` in the settings file.

**The limit:** none of this proves who answers. Sunshine tells its id to anybody who asks, and addresses and
hardware addresses can be taken over by another device in the same network, most easily while the host is
off. The same holds for an address you named, and for a name that is looked up by an unauthenticated
service such as multicast DNS. A device that copies the id of a host this computer is already paired with is
shown as paired; Moonlight is not asked about it by itself, but your own clicks run Moonlight against it, and
what protects you then is Moonlight's check of the host, which this plugin does not control. Use it in
networks you trust.

## A computer with two systems

A computer that starts another system may get another address there and runs another installation of
Sunshine. The widget keeps the hardware (MAC) address it saw at the address of a shared machine and, when
a host with that hardware address shows up elsewhere, lists it as that machine, so that "Stream …" stays
on its card. This works when

- the machine was reached at its own address at least once while the widget ran,
- the other system uses the same network card and does not randomize its address,
- this computer is in the same network segment, and
- Sunshine there announces itself, or this computer has talked to its new address for another reason.
  The widget does not search the network address by address.

Where that is not so, enter the other address or name under *Further addresses* of the machine. Either way
**each system has to be paired once**, since each has its own Sunshine. A system found by the hardware
address alone first needs *Ask Moonlight about it*, see above. The settings show the learned
hardware address and let you forget it.

The widget itself wakes no computer; a Wake-on-LAN plugin is for that. (Moonlight may send such a packet on its
own, see below.)

## What Moonlight does on its own

The widget runs `moonlight list`, `pair`, `stream` and `quit`, without a shell, with the host and app
names checked first. What it reads of Moonlight's files is described under
[Moonlight's keys and files](#moonlights-keys-and-files).

- Whether a host is paired is only known by asking Moonlight, so `moonlight list` is run once for a host
  that answers while the tab is shown, was never asked about, and needs no consent
  ([see above](#which-hosts-moonlight-is-asked-about)). Moonlight remembers a host it was asked about in its
  own list.
- Moonlight may send a Wake-on-LAN packet to a host it knows when it is asked about it.
- Pairing and quitting open a window of Moonlight. Close the pairing window once it says that pairing is
  complete; the widget then checks the result.
- The PIN is an argument of `moonlight pair` and so visible in the process list of this computer while
  pairing runs.
- A stream keeps running when Meerkat is closed or the widget is switched off.
- If another app runs on the host, Moonlight itself asks whether to end it. That is a window of its own
  also where the picture is shown in the tab.

## What is stored

In the settings file of Meerkat under `WidgetSettings.moonlight`: the stream settings, the added hosts,
which machines are hosts with their further and hardware addresses, the hosts you allowed (id, address,
hardware address), and for every installation Moonlight was asked about its id, name, address, whether it is
paired and its app names. No password, PIN or key.

## What is tested and what is not

**Since the move to Meerkat 2.0.0** only this was done: the automated tests, against the packages of nuget.org
and against the source of Meerkat, and a trial on a virtual X server (Xvfb with openbox, not a real desktop):
the plugin, packed as a release packs it, was loaded by Meerkat built from the tag `v2.0.0` with an empty home
folder, was listed as active on the *Plugins* page and showed its tab. In that run the plugin also streamed from
a stand-in for Moonlight and a made-up host: the picture was held in the tab (also with the interface scaled to
150 %), a key and a click reached it, and switching tabs, hiding the panel, pop out, back into the tab and
disconnect did what they should. There was no compositor, no Wayland and no real Moonlight or Sunshine. The
automated tests also run on Windows; the plugin, built from this source, was loaded by Meerkat 2.7.0 on Windows and showed its tab (it found a host and said that Moonlight is not installed there), and
Moonlight was never started there by it. **Any real use described below was before the move**, with a
build against the draft pull requests that led to Meerkat's Linux app.

**Automated tests** use stand-ins: a made-up Moonlight, network and X server inside the test process, small
HTTP and UDP responders and a small program of their own (`tests/Meerkat.Plugins.Moonlight.TestTool`) that
stands in for Moonlight where a test starts a real process, the same on Linux and Windows. They need no display, no Moonlight and no
Sunshine.

**Real use**, on one computer with KDE Plasma on Wayland, with a private build of that draft with further
changes, Moonlight 6.2.0 as a snap, and a Windows PC running Sunshine: the stream inside the tab worked, with
picture, mouse, keyboard, sound, pop out and back, hiding the panel, switching tabs and disconnect.

**Never tried on real hardware:** everything else, among it the consent before Moonlight is asked about a
host, which came after that use and is covered by the automated tests only. In particular other desktops than KDE Plasma on Wayland
(including a plain X11 session), pairing beyond what that use needed, Moonlight as a flatpak, a distribution
package or in any other packaging than the snap of version 6.2.0, hosts running another system than Windows,
recognising a computer with two systems, and everything on Windows as the client: finding Moonlight there,
asking it to end, and reading its process list and neighbour table, which the automated tests cover with
made-up data and a stand-in program only.

### Tests on an X server

Holding the window of another program is also tested against a stand-in for Moonlight
([tests/stand-in/moonlight](tests/stand-in/moonlight), needs `/usr/bin/python3` with `python3-xlib`) on a real
X server with a window manager. Use a virtual one, as windows appear on it:

```sh
Xvfb :99 -screen 0 1600x1000x24 & DISPLAY=:99 openbox &
DISPLAY=:99 MOONLIGHT_STAND_IN="$PWD/tests/stand-in/moonlight" dotnet test Meerkat.Plugins.Moonlight.slnx -c Release
```

Without `MOONLIGHT_STAND_IN` these tests do nothing and count as passed.

### Pictures

With `MOONLIGHT_SHOTS=/some/folder` set, `dotnet test` also draws the tab and the settings on made-up
hosts into that folder.

## No warranty

This is a private project, provided as is, without warranty of any kind and without any promise of support.
You use it at your own risk; see [LICENSE](LICENSE).

## License

MIT, see [LICENSE](LICENSE). What is taken from elsewhere is listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
