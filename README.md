# ol. deck

[![CI](https://github.com/Ray-ED101/ol-deck/actions/workflows/ci.yml/badge.svg)](https://github.com/Ray-ED101/ol-deck/actions/workflows/ci.yml)

A focused desk panel: a spare Android phone in landscape showing live PC
stats and big touch controls, paired over the home network to
**ol-DeckAgent**, a small Windows program with its own window.

Native Kotlin/Compose on the phone, C# on the PC. No cloud, no account, no
telemetry, and no arbitrary commands: the phone can only trigger the agent's
fixed action ids, programs chosen at the PC itself, and Windows shortcuts or hotkeys defined only at the PC.

## Status

**v0.6.1 on the `beta` branch is a beta, not a stable or store release.**
Update the phone and agent together (see SETUP.md). It is a personal
project under active development. Real-PC screenshots of v0.6 proved the
WPF agent renders modern and dark with the real layout, logos and sync; the
v0.6.1 placement, bullet and label changes are covered by automated tests
and local builds but still need wider real-device testing. Any v0.6.1
downloads are prerelease builds; you can also build from source below.

See [CHANGELOG.md](CHANGELOG.md) for what changed in each version.

## Features

### Panel

- Swipe-only landscape panel with page dots: **System**, **Home** and
  **Controls**. The start page is a setting; Home is the default.
- Live CPU (Windows' % Processor Utility counter, the metric Task Manager
  shows), memory, network rates and ping, storage, clock, and top processes
  grouped by app, sortable by true CPU or RAM rankings.
- Stress-coloured CPU history (only the stressed pieces), memory and
  storage warning colours, a sustained CPU/RAM alert that sounds once and
  dismisses itself in 10 seconds, phone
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

- A fixed catalogue of 15 actions: Chrome, Brave, Edge, VS Code, Files,
  Premiere, Photoshop, Notepad, Calculator, Task Manager, Settings, Mute,
  Lock PC, Sleep PC and Display Off. Each Shortcuts card keeps four distinct actions, chosen
  on the card in the editor; Controls is no longer exactly eight tiles.
- Programs chosen in the PC editor (up to 24, `.exe` only, no arguments
  or scripts) can be placed as PC app tiles. The phone receives an opaque
  id and a label, never a path.
- Command tiles: 12 fixed Windows shortcuts (screenshots, Game Bar and
  recording, Task View, clipboard history and more) plus up to 24 custom
  hotkeys defined only in the PC editor. No shell, paths, arguments,
  typing or macros; the phone sends only an opaque id, and success says
  the shortcut was sent, not that recording started.
- Apps the agent cannot find on the PC are shown disabled, honestly.
- Lock PC, Sleep PC and Display Off ask for confirmation. There is
  deliberately no shutdown or restart.

### Customization

- Full-screen portrait settings; Save, Cancel or Back returns to the panel
  on the same page with the connection untouched.
- Accent colour, Black / Soft dark / OLED minimal themes through design
  tokens, card corners, text size, start page, header toggles, idle dim
  level, sustained-load alert level, clock format, date and GitHub CI
  toggles, and separately customizable warning and critical stress
  colours (presets, RGB sliders or #RRGGBB).
- A landscape layout editor, opened from Settings: every page is a 48x24
  grid of tile instances. Drag to move or swap at each card's own size (never a push cascade),
  resize clamped at neighbours and size limits, remove and add, undo,
  reset a page or every page, and empty space is preserved. Any of the
  17 tile kinds can go on any page, any number of times grid space
  allows: the 12 built-in cards (Clock, CPU, Memory, Network, Now
  playing, Shortcuts, Volume, CPU history, Memory (detailed), Storage,
  Network (large) and Top processes - the parenthetical words only
  distinguish catalogue and inspector entries; placed titles stay plain)
  and your own action tile (label and icon), stat tile (CPU, memory,
  network, ping, phone battery, uptime or a chosen drive, in a style the
  metric can honestly wear), note tile, PC app tile, or command tile.
  Both editors always offer the full catalogue, adding never removes an
  entry, and duplicates keep unique ids and independent configuration.
  Grid space is the practical limit: 48x24 with an 8x8 minimum tile
  holds at most 18 tiles a page, below the 32-a-page validation safety
  bound. Note text is stored exactly as typed; a line beginning "- "
  renders as a bullet with a hanging indent, while ordinary, blank,
  "-x" and "-" lines stay as they are. Layouts are versioned, saved per
  page apart from settings, and a corrupt page falls back alone. Old
  picker choices migrate into the first layout; Settings no longer has
  pickers or order arrows, and defaults, reset and migration are
  unchanged by unrestricted placement.

### PC editor

- **Edit layout** in the agent window edits the paired phone from the PC:
  drag, swap at each card's own size, resize, add and remove tiles with the
  mouse, every user text editable (deck name, tile titles and subtitles,
  notes, labels), custom accent and stress colours, and the panel settings.
  Live values cannot be typed over. The phone syncs its config per device, Save queues
  a revision the phone applies within about two seconds, and a phone change
  in the meantime asks Reload or Overwrite instead of silently winning.
  The library is sectioned (Cards, Actions, Stats, PC apps, Commands,
  Notes), always offers the full catalogue on every page, duplicates
  included, and PC app and command setup lives in the editor itself.
  Its page selector says "Control" on one line; the page itself is
  still Controls everywhere else. Note lines beginning "- " preview as
  bullets, as they render on the phone.

### Windows agent

- Windowed program showing the PC name, IP address and port separately, a
  6-digit pairing code valid for 10 minutes, and a New code button
  (Ctrl+R).
- Closing the window hides it to the system tray; optional per-user
  "Start with Windows", off by default; single instance.
- Paired-device list with connected/last-seen status and immediate
  revocation.
- Pairing lockout with escalating backoff after repeated wrong codes.
- A Public-network warning for the shown connection, Copy IP / IP:port,
  a bounded rotating log with Copy diagnostics (no codes, tokens, names,
  addresses or program locations), and a clean
  `--quit` for a future installer.

## Architecture

- `android/` - native Kotlin/Jetpack Compose app (`com.rayed.deck`), no
  third-party HTTP library. See [android/README.md](android/README.md).
- `agent/` - C#/.NET Windows agent: a platform-free core library with the
  pairing, validation, selection and maths logic, a Windows half (code-only WPF
  windows, tray icon, Kestrel minimal APIs, PDH/P/Invoke stats, Core Audio,
  WinRT media sessions), and xUnit tests for the core. See
  [agent/README.md](agent/README.md), which also documents the protocol.

The phone talks to the agent over plain HTTP on the home LAN, port 8767,
using a small versioned JSON protocol (`/api/v1`). Pairing uses a short-lived
single-use code shown on the PC; afterwards the phone holds a random token
and the PC stores only its hash. The phone can trigger fixed action ids, set
a volume level, seek, select a media session by opaque id, and open a
PC-chosen program or a PC-defined shortcut by opaque id. It can never
send a shell command, a hotkey definition, a file path, a host to ping, or
arguments; there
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
optimistic tap reconciliation, the layout engine and its codec,
customization choices, parsing and bounds)
is kept separate from platform code so it can be tested directly.

## Security and limitations

- **Trusted home network only.** Plain HTTP on the LAN, so traffic including
  the pairing code and token is not encrypted. Never port-forward port 8767
  and never pair on untrusted Wi-Fi. See [SECURITY.md](SECURITY.md).
- The Windows executable is not code-signed, so SmartScreen may warn.
- Update both sides to v0.6.1 together, and do not leave an old PC
  editor save pending. An older agent refuses a duplicate or cross-page
  layout (or one past its old size cap) whole, leaving the phone layout
  untouched; a new agent queues such an edit whole for an older phone,
  which will not apply or acknowledge it. Nothing is silently dropped
  or trimmed, but a pending old PC save could supersede phone duplicates.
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
- The editor is swap-only: growing a tile on a full page means shrinking
  or removing a neighbour first. There are no templates, import/export,
  wallpapers, unlimited pages or dragging a tile directly between
  pages (any kind can simply be added on any page instead), custom tiles are
  configured when added (the Shortcuts card can be re-chosen; other custom
  tiles are removed and re-added to change, their logo excepted). PC
  Registry and text bounds still apply - 24 PC apps, 24 custom hotkeys
  beside the 12 built-in shortcuts, four distinct actions in one
  Shortcuts card, a 140-character note - and a long note in a small
  phone tile clips at the card edge. PC
  app tiles show the program's real extracted logo where Windows has one,
  and launch tiles can use your own phone-picked image. Network rates can still double-count a VPN tunnel; that
  fix was not attempted in v0.4 because it needs a real PC with a VPN to
  verify. No GPU monitor, per-app volume, HTTPS/QR pairing, discovery or
  installer yet.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md).

## Licence

MIT. See [LICENSE](LICENSE).
