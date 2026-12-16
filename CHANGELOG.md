# Changelog

ol-deck is a beta project. Versions between the public betas were local
development builds; this changelog summarises them rather than pretending
each one was a release. Update the agent and the phone app together,
agent before or at the same time as the APK.

## v0.7.8-beta — December 2026

The first public beta since v0.6.1-beta, covering the v0.7 line. The
Windows agent was rebuilt in WinUI 3 (the WPF interface is history), and
both sides gained the editor and control work below. Wider real-device
testing is still needed.

- **WinUI 3 agent.** C# / .NET 10, unpackaged and self-contained as a
  folder, not a single executable. WinUI tooling is Windows-only, so the
  agent builds on Windows or in Windows CI; Core and its tests remain
  platform-free. Tray, optional auto-start off by default.
- **Two full agents from one codebase.** Normal (`ol-DeckAgent.exe`, no
  admin rights, recommended) and Admin (`ol-DeckAgent-Admin.exe`, UAC at
  launch), with the same pairing, configuration, port and version — run
  either, not both. Admin covers elevated tasks such as closing Task
  Manager (confirmed fixed on the developer's PC); ordinary apps it
  launches are de-elevated, Task Manager excepted.
- **More live tiles.** GPU monitoring alongside CPU, memory, network,
  storage and processes; clock, stats and notes; stress alerts and idle
  dimming; network speed in Mb/s or MB/s on the phone; real, editable
  CPU/GPU names (blank means automatic). CPU temperature only from an
  already-running LibreHardwareMonitor/OpenHardwareMonitor, GPU
  temperature NVIDIA NVML only, and per-process network still not shipped
  rather than faked.
- **More controls.** Per-app volume mixer beside master volume,
  brightness and a brightness mixer, fixed app shortcuts with running
  highlight and tap-again graceful close (never force-kill), PC app
  tiles, Windows command/hotkey tiles, and notification-panel controls:
  Location, Night light, Focus assist and VPN toggles where Windows
  allows, All settings, Connect, Project and Screen snip actions, and a
  Network tile left unavailable for Ethernet safety. Media sessions keep
  artwork and seek where supported.
- **A full editor on both devices.** Drag-and-drop, resize and swaps on a
  48×24 grid, including cluster swaps when the geometry allows; any tile
  on any page with duplicates; pages added, renamed and deleted (minimum
  one), with page cycling on or off; a tile element editor with movable,
  resizable elements and absolute decimal-cell sizes; custom icons,
  themes and colours with a colour wheel; editable titles; per-device
  synced configuration with conflict handling; and PC-editor tile
  previews rendered by the phone itself.
- **Security model unchanged.** Short-lived 6-digit pairing code, random
  token stored hashed, authenticated endpoints, pairing lockout, plain
  HTTP on home LAN port 8767 only, and no arbitrary commands, paths,
  arguments or shell input from the phone — fixed actions and
  agent-issued opaque IDs only.
- **Known issue:** the screen-recording tile may not highlight while Game
  Bar records, confirmed still not lighting on the developer's PC.
  Recording itself starts and stops; detection is evidence-based and
  never faked, to be looked into later.
- Verified with 348 Android unit tests, 631 agent tests, a
  `dotnet format` check and Android lint with 0 errors. Unsigned agent,
  debug-signed APK, no discovery/QR/HTTPS yet; an installer is planned
  for the final stable version.

## v0.6.1-beta — 2026-12-14

- Any tile kind on any page, duplicates included, each with independent
  configuration; both editors always offer the full catalogue.
- Note lines beginning "- " render as bullets, with the raw text kept.
- Mixed versions refuse layouts they cannot represent, whole, rather than
  silently dropping or trimming tiles.
- WPF-era agent interface, since replaced by WinUI 3.

## v0.4–v0.6 — 2026-12-14 (local development builds)

- The 48×24 layout editor and custom tiles, then the PC layout editor
  with synced configuration, command tiles, and kept-size swaps that are
  refused when they cannot fit.
- The agent interface moved through WinForms to WPF during this line;
  both are history now.

## v0.3.4 — 2026-12-13

- Multiple Windows media sessions: Auto follows what is playing, a source
  can be pinned, and controls, seek and artwork target the session shown.
- Sessions are named to the phone by opaque agent-issued IDs only.

## v0.3–v0.3.3 — 2026-12-13 (local development builds)

- Tray agent, optional auto-start, paired-device management with
  revocation, real media artwork, idle dimming and pairing lockout.
- Swipe-only pages, phone settings and customisation, and faster,
  optimistic controls.

## v0.2.1 — 2026-12-13

- Cards use their space: CPU sparkline, warning colours, custom volume
  slider, processes grouped by app, mute state and Lock PC confirmation.

## v0.2 — 2026-12-13

- Renamed to ol-deck / ol-DeckAgent, portrait pairing, live volume while
  dragging, swipeable pages and a windowed agent. Confirmed on the
  developer's real phone and PC.

## v0.1 — 2026-12-13

- First native Kotlin/Compose landscape panel and C# Windows agent:
  single-use pairing code, hashed token, live stats, media and volume,
  and fixed shortcuts behind an action allowlist.
