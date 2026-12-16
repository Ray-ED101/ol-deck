# ol-deck — Android panel (v0.7.8-beta)

The phone half of [ol-deck](../README.md): a native Kotlin and Jetpack
Compose app that turns a spare Android phone into a landscape desk panel
for a Windows PC, over the home Wi-Fi/LAN. This is a beta; wider
real-device testing is still needed.

- Package: `com.rayed.deck`
- minSdk 26, target/compile SDK 36
- Version 0.7.8, versionCode 21

## What it shows and controls

- Live CPU, GPU, memory, network, storage and top-process tiles, plus
  clock, stats and notes
- Windows media sessions with artwork and seek, where the playing app
  supports them
- Master volume and a per-app volume mixer; brightness and a brightness
  mixer
- Fixed app shortcuts that highlight while running, with tap-again
  graceful close — never force-kill — plus PC app tiles and Windows
  command/hotkey tiles chosen on the PC
- Notification-panel controls: Location, Night light, Focus assist and
  VPN toggles where Windows allows, All settings, Connect, Project and
  Screen snip actions, and a Network tile left unavailable for Ethernet
  safety
- Stress alerts, idle dimming for an always-on panel, and network speed
  in Mb/s or MB/s, set on the phone

## The editor

The panel is yours to arrange, on the phone or in the PC editor:

- Drag-and-drop, resize and swaps on a 48×24 grid, including swapping one
  large tile with a cluster of small ones when the geometry allows
- Any tile on any page, duplicates included, grid permitting
- Pages added, renamed and deleted (minimum one), with page cycling on
  or off
- A tile element editor: move and resize elements inside a tile, with
  absolute decimal-cell sizes
- Custom icons, per-tile themes and colours from a colour wheel, and
  editable titles, including CPU/GPU names where blank means automatic
- Configuration synced per device, with conflict handling

The phone also renders its own tiles for the PC editor's previews, so the
PC shows the real panel rather than an approximation. Those renders are
ol-deck's own tiles only, not screen recording.

## Pairing and security limits

Pairing uses the short-lived 6-digit code shown by the agent, then a
random token that the PC stores only as a hash. Endpoints are
authenticated and repeated wrong codes lock pairing out.

Traffic is plain HTTP on home LAN port 8767: **never port-forward the
agent, and never pair on untrusted Wi-Fi.** There is no discovery, QR
pairing or HTTPS yet, so the PC's address is typed once.

The app can never send arbitrary commands, paths, arguments or shell
input. It triggers only fixed actions and agent-issued opaque IDs; PC
apps and hotkeys are chosen on the PC. See [../SECURITY.md](../SECURITY.md)
and [../SETUP.md](../SETUP.md).

## Building

Needs JDK 21, the Android SDK platform 36, and Gradle 9.8.2 installed
manually — the binary wrapper jar is not in this repository, plainly.
From a fresh clone, in this `android/` directory:

```sh
gradle testDebugUnitTest lintDebug assembleRelease
```

The APK is debug-signed, as a personal sideload rather than a store
release, so Android install warnings are expected.

Pure logic — the layout engine and codec, validation, formatting,
customisation choices and sync decisions — is kept separate from the
Compose UI so it can be tested directly. v0.7.8-beta is verified with 348
Android unit tests and lint with 0 errors. Tests are not device proof:
the panel still needs real phones, which is why this is a beta.

## Known limits

- Beta: wider real-device testing is still needed.
- The screen-recording tile may not highlight while Game Bar records,
  confirmed still not lighting on the developer's PC. Recording itself
  starts and stops; detection is evidence-based and never faked, to be
  looked into later.
- CPU temperature only if LibreHardwareMonitor or OpenHardwareMonitor is
  already running on the PC (current LibreHardwareMonitor through its
  loopback Remote Web Server on port 8085 — do not port-forward it). GPU
  temperature is NVIDIA NVML only. Per-process network usage is not
  shipped.
- Artwork and seek depend on what the playing app reports to Windows.
- Update both sides together, agent before or at the same time as the APK.
