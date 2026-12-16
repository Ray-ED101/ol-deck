# ol-DeckAgent — Windows agent (v0.7.8-beta)

The Windows half of [ol-deck](../README.md): a C# / .NET 10 WinUI 3 agent
for Windows 10/11 x64 that serves live stats and fixed controls to a
paired Android phone over the home LAN, and hosts the PC layout editor.
This is a beta; wider real-device testing is still needed.

WinUI 3 is the agent interface now. The earlier WPF interface is history.

## Running it

The release zip contains two full agents from one codebase. They share
the same pairing, configuration, port (8767) and version — run either,
not both:

- **`normal\ol-DeckAgent.exe`** — no admin rights (`asInvoker`), the
  recommended default.
- **`admin\ol-DeckAgent-Admin.exe`** — elevated
  (`requireAdministrator`), with a UAC prompt at launch. Only needed for
  elevated tasks such as closing Task Manager, activating and closing
  other elevated apps, protected process data where Windows allows it,
  and the Location device switch. Ordinary apps it launches are
  de-elevated, with Task Manager as the narrow exception. Running
  elevated is riskier. Task Manager open/close in the Admin agent is
  confirmed fixed on the developer's PC.

Each agent is an unpackaged, self-contained **folder**, not a single
executable: keep the whole folder together, extract updates to a fresh
folder, and quit any old agent first (tray → **Quit**). The agent is
unsigned, so SmartScreen warnings are expected.

If Windows Firewall asks, allow **Private** networks only. The window
shows the IP address, port and a short-lived 6-digit pairing code. The
agent lives in the system tray, with optional auto-start off by default.
Full steps: [../SETUP.md](../SETUP.md).

## What the agent provides

- Live CPU, GPU, memory, network, storage and process data, clock and
  stats, with real CPU/GPU names where Windows reports them
- Windows media sessions, with artwork and seek where the playing app
  supports them
- Master and per-app volume, brightness and a brightness mixer
- Fixed app shortcuts with running state and graceful close (never
  force-kill), PC app tiles, and Windows command/hotkey tiles — PC apps
  and hotkeys are chosen and defined here, on the PC
- Notification-panel controls: Location, Night light, Focus assist and
  VPN toggles where Windows allows, All settings, Connect, Project and
  Screen snip actions, and a Network tile left unavailable for Ethernet
  safety
- The PC layout editor: drag-and-drop, resize and swaps including cluster
  swaps on a 48×24 grid, any tile on any page with duplicates, pages
  added, renamed and deleted (minimum one), page cycling on or off, a
  tile element editor with absolute decimal-cell sizes, custom icons,
  themes and colours with a colour wheel, editable titles including
  CPU/GPU names (blank means automatic), per-device synced configuration
  with conflict handling, and tile previews rendered by the phone itself

## Security limits — read this

Plain HTTP on home LAN port 8767 only: **never port-forward it, and never
pair on untrusted Wi-Fi.** Pairing uses a short-lived 6-digit code, then a
random token stored only as a hash; endpoints are authenticated and
repeated wrong codes lock pairing out.

The phone can never send arbitrary commands, paths, arguments or shell
input. There is no endpoint that accepts them — only fixed actions and
agent-issued opaque IDs, in both the normal and Admin agents. Elevation
does not widen the phone's allowlist, but an elevated network-facing
program is still riskier. See [../SECURITY.md](../SECURITY.md).

## Building

WinUI tooling is Windows-only, so the agent builds on Windows or in
Windows CI; the Core library and its tests are platform-free. The agent
targets `net10.0-windows10.0.19041.0` and needs the .NET 10 SDK and
MSBuild (Visual Studio). From a fresh clone, in this `agent/` directory:

```powershell
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Restore /p:Configuration=Release /p:Platform=x64 /p:RestoreLockedMode=true
dotnet restore tests\RayedDeck.Tests\RayedDeck.Tests.csproj --locked-mode
dotnet format RayedDeck.slnx --verify-no-changes --no-restore
dotnet test tests\RayedDeck.Tests\RayedDeck.Tests.csproj --configuration Release --no-restore
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Publish /p:Configuration=Release /p:Platform=x64 /p:PublishDir=$PWD\artifacts\normal\
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Clean /p:Configuration=Release /p:Platform=x64
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Publish /p:Configuration=Release /p:Platform=x64 /p:AgentFlavor=Admin /p:PublishDir=$PWD\artifacts\admin\
```

Restores are locked in both cases, so a lockfile that no longer matches
fails by name instead of being quietly rewritten. Clean between flavours:
the Admin publish renames the assembly and swaps the manifest, and must
not reuse the normal outputs. Same project, same code; the name and
manifest are the difference.

Each publish is an unpackaged, self-contained folder — deliberately not a
single file. The whole folder is the agent.

Layout:

- `src/RayedDeck.Core` — platform-free logic: pairing and lockout, token
  hashing, validation, the action allowlist, the layout engine and synced
  configuration codec, and the maths and parsing behind the tiles.
- `src/RayedDeck.Agent` — the Windows half: WinUI windows and tray, the
  LAN HTTP service, Windows stats, audio, media sessions, brightness,
  fixed Windows controls, and the layout and tile element editors.
- `tests/RayedDeck.Tests` — the agent test suite (631 tests in
  v0.7.8-beta), plus a `dotnet format` check.

Internal project and namespace names retain `RayedDeck`; the product and
executables are ol-DeckAgent.

## Known limits

- Beta: wider real-device testing is still needed. A Windows build proves
  compilation and publishing, not behaviour on every PC.
- The screen-recording tile may not highlight while Game Bar records,
  confirmed still not lighting on the developer's PC. Recording itself
  starts and stops; detection is evidence-based and never faked, to be
  looked into later.
- CPU temperature only if LibreHardwareMonitor or OpenHardwareMonitor is
  already running — current LibreHardwareMonitor releases through its
  loopback Remote Web Server on port 8085, which must not be
  port-forwarded. Administrator rights alone are not a sensor.
- GPU temperature is NVIDIA NVML only. Per-process network usage is not
  shipped.
- Unsigned, so SmartScreen may warn. No discovery, QR pairing or HTTPS
  yet. An installer is planned for the final stable version, not now.
- Update both sides together, agent before or at the same time as the APK.
