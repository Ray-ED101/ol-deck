# ol. deck

[![CI](https://github.com/Ray-ED101/ol-deck/actions/workflows/ci.yml/badge.svg)](https://github.com/Ray-ED101/ol-deck/actions/workflows/ci.yml)

A focused desk panel: a spare Android phone in landscape showing live PC
stats and big touch controls, paired over the home network to
**ol-DeckAgent**, a small Windows program with its own window.

Native Kotlin/Compose on the phone, C# on the PC. No cloud, no account, no
telemetry, and no arbitrary commands: the phone can only trigger the agent's
fixed action ids.

## Status

Current version is **v0.3.4**. It is a personal project under active
development, not a store release. v0.2 and v0.2.1 were checked on the
author's real phone and PC; several v0.3-v0.3.3 features and the v0.3.4
multiple-media fix are covered by automated tests and local builds but are
still awaiting a full real-device pass. There are no published binaries in
this repository yet; build from source using the instructions below.

See [CHANGELOG.md](CHANGELOG.md) for what changed in each version.

## Features

### Panel

- Swipe-only landscape panel with page dots: **System**, **Home** and
  **Controls**. The start page is a setting; Home is the default.
- Live CPU (Windows' % Processor Utility counter, the metric Task Manager
  shows), memory, network rates and ping, storage, clock, and top processes
  grouped by app, sortable by true CPU or RAM rankings.
- Memory and storage warning colours, a sustained CPU/RAM alert, phone
  battery in the header, and an optional public GitHub repository's latest
  CI run in the Clock card.
- Idle dimming with a waking tap that cannot press anything underneath.
- Controls that feel instant: optimistic play/pause and mute, an immediate
  refresh after actions, and no stale cached media snapshot after a tap.

### Media

- Now Playing with the real Windows artwork thumbnail when the playing app
  provides one, a progress bar, and seek where the app supports it.
- Every Windows media session is enumerated, not just Windows' current
  pick. Auto follows what is playing and stays on the last shown source
  when everything is paused; with two or more sources a switch on the card
  pins a preferred one.
- Play/pause, next, previous, seek, timeline and artwork target the shown
  session rather than a global media key. The phone only ever sends an
  opaque id the agent issued.
- Live volume slider while dragging, tap the speaker to mute, and the real
  output device name.

### Controls

- Exactly 8 orderable Controls tiles and 4 editable, orderable Home
  shortcuts, chosen from a fixed catalogue of 15: Chrome, Brave, Edge,
  VS Code, Files, Premiere, Photoshop, Notepad, Calculator, Task Manager,
  Settings, Mute, Lock PC, Sleep PC and Display Off.
- Apps the agent cannot find on the PC are shown disabled, honestly.
- Lock PC, Sleep PC and Display Off ask for confirmation. There is
  deliberately no shutdown or restart.

### Customization

- Full-screen portrait settings; Save, Cancel or Back returns to the panel
  on the same page with the connection untouched.
- Accent colour, Black / Soft dark / OLED minimal themes through design
  tokens, card corners, text size, start page, header toggles, idle dim
  level, sustained-load alert level, clock format, date and GitHub CI
  toggles. Warning colours are never themed.

### Windows agent

- Windowed program showing the PC name, IP address and port separately, a
  6-digit pairing code valid for 10 minutes, and a New code button
  (Ctrl+R).
- Closing the window hides it to the system tray; optional per-user
  "Start with Windows", off by default; single instance.
- Paired-device list with connected/last-seen status and immediate
  revocation.
- Pairing lockout with escalating backoff after repeated wrong codes.

## Architecture

- `android/` - native Kotlin/Jetpack Compose app (`com.rayed.deck`), no
  third-party HTTP library. See [android/README.md](android/README.md).
- `agent/` - C#/.NET Windows agent: a platform-free core library with the
  pairing, validation, selection and maths logic, a Windows half (WinForms
  window and tray, Kestrel minimal APIs, PDH/P/Invoke stats, Core Audio,
  WinRT media sessions), and xUnit tests for the core. See
  [agent/README.md](agent/README.md), which also documents the protocol.

The phone talks to the agent over plain HTTP on the home LAN, port 8767,
using a small versioned JSON protocol (`/api/v1`). Pairing uses a short-lived
single-use code shown on the PC; afterwards the phone holds a random token
and the PC stores only its hash. The phone can trigger fixed action ids, set
a volume level, seek, and select a media session by opaque id. It can never
send a command, a file path, an app id, a host to ping, or arguments; there
is no endpoint that accepts them. Request bodies are capped and validated at
the boundary.

## Setup

Both devices must be on the same home network; the PC can be on Ethernet
while the phone is on Wi-Fi. Run the agent on the PC, allow **Private**
networks only if Windows Firewall asks, install the phone app, then enter
the IP address, port and 6-digit code shown by the agent.

[SETUP.md](SETUP.md) has the full pairing steps, firewall notes, security
limits and troubleshooting. Read its security section once before running
this.

## Building from a fresh clone

### Android

Needs JDK 21, Gradle 9.8.2, and the Android SDK (platform 36):

```sh
cd android
gradle testDebugUnitTest lintDebug assembleRelease
```

The Gradle wrapper jar is a binary and is not in this GitHub repository, so
a fresh clone has no working `gradlew`; install Gradle 9.8.2 manually and
invoke `gradle` directly, as CI does. The release build is minified and
signed with the local debug key because it is a personal sideload, not a
store release, so your build will not install in place over someone else's.

### Windows agent

Needs the .NET 10 SDK (`agent/global.json` selects the SDK and test runner):

```sh
cd agent
dotnet test tests/RayedDeck.Tests -c Release
dotnet publish src/RayedDeck.Agent -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

The agent targets Windows 10 2004 or later and also cross-compiles from
Linux/macOS. The self-contained single file needs no .NET install on the PC.
Its icon is generated during the build from text source, and the Android
launcher icon is vector XML, so no binary icons are stored here.

## Testing and CI

CI runs on every push and pull request: Android unit tests, lint and the
release build, plus the agent format check, core tests and a cross-compiled
Windows publish. Pure logic (pairing and lockout, media session selection,
optimistic tap reconciliation, customization choices, parsing and bounds)
is kept separate from platform code so it can be tested directly.

## Security and limitations

- **Trusted home network only.** Plain HTTP on the LAN, so traffic including
  the pairing code and token is not encrypted. Never port-forward port 8767
  and never pair on untrusted Wi-Fi. See [SECURITY.md](SECURITY.md).
- The Windows executable is not code-signed, so SmartScreen may warn.
- No discovery/mDNS and no Wake-on-LAN: the address is typed once, and a new
  DHCP address means pairing again. One paired PC, one fixed port.
- No per-app network ranking and no GPU monitor yet. Per-process network
  bytes need elevation on Windows, so rather than fake the number or demand
  admin rights, it is not offered. Details in
  [agent/README.md](agent/README.md).
- Windows media sessions have no identity beyond their app and place in the
  enumeration, so two sessions from the same app have documented limits: one
  closing can renumber the survivor.
- Artwork, timeline and seek depend on what the playing app reports to
  Windows. Ping is one ICMP echo to the fixed address 1.1.1.1 at most every
  ten seconds; the optional GitHub CI line contacts api.github.com only if
  you set a public repository.
- The grids are fixed in shape. There is no layout editor or custom widgets
  yet.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md).

## Licence

MIT. See [LICENSE](LICENSE).
