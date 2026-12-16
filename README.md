# ol-deck

**Turn a spare Android phone into a desk panel for your Windows PC.**

ol-deck is a native Android panel and a Windows agent that talk over your
home Wi-Fi/LAN. Put the phone in landscape on a stand and it shows live PC
stats, media, volume and brightness controls, app shortcuts and notes —
arranged exactly the way you want them, from an editor on either device.

Built by Rayed Mohammad Hannan. MIT licensed.

> **Status: v0.7.8-beta.** This is a beta. It is tested and used on the
> developer's own phone and PC, but wider real-device testing is still
> needed, so expect rough edges on hardware and Windows setups it has not
> met yet. Known issues are listed plainly below rather than hidden.

## What it does

### Live PC information

- CPU, GPU, memory, network, storage and top-process tiles, updated live
- Clock and stats tiles, stress alerts, and idle dimming for an always-on
  panel
- Network speed in Mb/s or MB/s, chosen on the phone
- Real CPU/GPU names where Windows reports them, with editable titles —
  leave a CPU or GPU name blank and the automatic name is used

### Media and sound

- Windows media sessions with artwork and seek, where the playing app
  supports them
- Master volume plus a per-app volume mixer

### Controls

- Display brightness, including a brightness mixer for multiple monitors
- Fixed app shortcuts that highlight while the app is running; tap again
  for a graceful close — apps are never force-killed
- PC app tiles for programs you choose on the PC
- Windows command and hotkey tiles, defined on the PC
- Notification-panel controls: Location, Night light, Focus assist and
  VPN toggles where Windows allows them, plus All settings, Connect,
  Project and Screen snip actions. The Network tile is deliberately
  unavailable, for Ethernet safety — a panel should not be able to cut
  the connection it depends on
- Notes tiles

### A layout editor, not a fixed dashboard

Customisation is the point of the project, so the editor is a first-class
feature on both the phone and the PC:

- A 48×24 grid per page, with drag-and-drop, resize, and swaps —
  including swapping one large tile with a cluster of small ones when the
  geometry allows it
- Any tile on any page, duplicates included, as long as the grid has room
- Pages you can add, rename and delete (minimum one), with page cycling
  you can turn on or off
- A tile element editor: move and resize the elements inside a tile, with
  absolute decimal-cell sizes so an element means the same size across
  tiles
- Custom icons, per-tile themes and colours picked with a colour wheel,
  and editable titles
- Configuration synced per device, with conflict handling instead of
  silent overwrites
- In the PC editor, tile previews are rendered by the phone itself, so
  what you edit is what the panel actually shows

The agent lives in the system tray, with optional auto-start that is off
by default.

## Two agents: normal and Admin

One codebase ships as two full agents. They share the same pairing,
configuration, port and version — **run either, not both**.

| | Normal (recommended) | Admin |
|---|---|---|
| Executable | `normal\ol-DeckAgent.exe` | `admin\ol-DeckAgent-Admin.exe` |
| Rights | No admin rights (`asInvoker`) | Administrator (`requireAdministrator`), UAC prompt at launch |
| Use it when | Almost always | You specifically need elevated tasks |

Admin exists only for the narrow tasks Windows reserves for elevated
programs, such as closing Task Manager, activating and closing other
elevated apps, protected process data where Windows allows it, and the
Location device switch. Ordinary apps launched by the Admin agent are
de-elevated, with Task Manager as the narrow exception. Running elevated
is riskier, so the normal agent is the default. Task Manager open/close
in the Admin agent is confirmed fixed on the developer's PC.

Each agent is an unpackaged, self-contained folder, not a single
executable — keep the whole folder together.

## Security in one paragraph

Pairing uses a short-lived 6-digit code shown on the PC, then a random
token; the PC stores only a hash of the token, endpoints are
authenticated, and repeated wrong codes lock pairing out. The phone can
never send arbitrary commands, paths, arguments or shell input: it can
only trigger fixed actions and agent-issued opaque IDs, and PC apps and
hotkeys are chosen on the PC. Traffic is plain HTTP on LAN port 8767, so
this is for a trusted home network only — **never port-forward it, and
never pair on untrusted Wi-Fi.** Read [SECURITY.md](SECURITY.md) once
before running it.

## Getting started

You need an Android phone (API 26 or newer) and a Windows 10/11 x64 PC on
the same home network. The PC can be on Ethernet while the phone is on
Wi-Fi.

1. Download the APK and the agent zip from the v0.7.8-beta release.
2. Extract the agent to a fresh folder and run
   `normal\ol-DeckAgent.exe`. If Windows Firewall asks, allow **Private**
   networks only.
3. Install the APK on the phone, then enter the IP address, port and
   6-digit code shown by the agent.

[SETUP.md](SETUP.md) has the full steps and troubleshooting. Update the
agent and the app together — agent before, or at the same time as, the
APK — and quit any old agent first.

## Architecture

- `android/` — native Kotlin and Jetpack Compose app
  (`com.rayed.deck`, minSdk 26, target/compile SDK 36, version 0.7.8,
  versionCode 21). See [android/README.md](android/README.md).
- `agent/` — C# / .NET 10 WinUI 3 Windows agent
  (`net10.0-windows10.0.19041.0`), published as an unpackaged
  self-contained folder. WinUI tooling is Windows-only, so the agent
  builds on Windows or in Windows CI; the Core library and its tests are
  platform-free. See [agent/README.md](agent/README.md).

The phone talks to the agent over plain HTTP on the home LAN, port 8767,
using a small versioned JSON protocol. Pure logic — pairing, validation,
the layout engine, codecs and maths — is kept separate from platform code
so it can be tested directly. WinUI 3 is the agent interface now; the
earlier WPF interface is history (see [CHANGELOG.md](CHANGELOG.md)).

## Building from a fresh clone

### Android

Needs JDK 21, the Android SDK platform 36, and Gradle 9.8.2 installed
manually — the binary wrapper jar is not in this repository, plainly.

```sh
cd android
gradle testDebugUnitTest lintDebug assembleRelease
```

### Windows agent

Needs Windows, the .NET 10 SDK and MSBuild (Visual Studio). From
`agent/`:

```powershell
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Restore /p:Configuration=Release /p:Platform=x64 /p:RestoreLockedMode=true
dotnet restore tests\RayedDeck.Tests\RayedDeck.Tests.csproj --locked-mode
dotnet format RayedDeck.slnx --verify-no-changes --no-restore
dotnet test tests\RayedDeck.Tests\RayedDeck.Tests.csproj --configuration Release --no-restore
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Publish /p:Configuration=Release /p:Platform=x64 /p:PublishDir=$PWD\artifacts\normal\
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Clean /p:Configuration=Release /p:Platform=x64
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Publish /p:Configuration=Release /p:Platform=x64 /p:AgentFlavor=Admin /p:PublishDir=$PWD\artifacts\admin\
```

Clean between the two publishes: the Admin flavour renames the assembly
and swaps the manifest, and must not reuse the normal outputs.

## Testing and CI

v0.7.8-beta is verified with 348 Android unit tests, 631 agent tests, a
`dotnet format` check, and Android lint with 0 errors. CI runs Android
tests, lint and the APK build on Ubuntu, and the agent format check,
tests and normal/Admin publishes on a Windows runner.

Tests are not device proof: Windows calls, display and audio hardware,
and the panel itself still need real devices, which is why this is a beta.

## Known issues and limits

- **Beta.** Wider real-device testing is still needed.
- **The screen-recording tile may not highlight while Game Bar is
  recording.** This is confirmed still not lighting on the developer's
  PC. Recording itself starts and stops; detection is evidence-based and
  never faked, and this is to be looked into later.
- CPU temperature appears only if LibreHardwareMonitor or
  OpenHardwareMonitor is already running. Current LibreHardwareMonitor
  releases are read through its loopback Remote Web Server on port 8085 —
  do not port-forward that either. No bogus temperature is shown without
  a real sensor source.
- GPU temperature is NVIDIA NVML only.
- Per-process network usage is not shipped, rather than faked.
- The Windows agent is unsigned and the APK is debug-signed, so
  SmartScreen and Android install warnings are expected.
- No device discovery, QR pairing or HTTPS yet: the address is typed
  once, on a trusted home network.
- An installer is planned for the final stable version, not now. The
  beta agent is a folder you extract and run.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Bug reports from real devices are
especially useful at this stage — please say what phone, Android version,
Windows version and agent (normal or Admin) you used, and never include
pairing codes or tokens.

## Licence

MIT. See [LICENSE](LICENSE).
