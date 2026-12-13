# rayed. deck — Android panel (v0.1)

The phone half of rayed. deck: a genuinely native Kotlin + Jetpack Compose
landscape desk panel for a spare Android phone, paired over the home network
to the small Windows agent in `../agent`. Original code, written for this
project; no WebView, no cloud, no account, no telemetry.

## What it shows

- **Home** — local clock and date, PC uptime, CPU, memory, network down/up
  with a history sparkline, now playing (or an honest "Nothing playing")
  with media keys, Chrome / VS Code / Files / Lock PC shortcuts, and the PC
  volume slider.
- **System** — CPU history chart, memory, fixed drives, network, top
  processes.
- **Controls** — big buttons for the agent's fixed actions only: Chrome,
  VS Code, Files, Premiere, Task Manager, Settings, Mute, Lock PC. Apps the
  PC does not have stay visible but disabled.

State polls about once a second. A sleeping PC or dropped Wi-Fi becomes a
clear disconnected screen with retry and unpair, and recovers by itself.
There is no sample or fake data anywhere in the real app.

## Pairing and security limits

Run `RayedDeckAgent.exe` on the PC and enter the address and 6-digit code
it prints (port 8767 is assumed). The address and token live in the app's
private storage with backups disabled; unpairing revokes the token on the
PC when it can be reached and always forgets it on the phone.

v0.1 uses **plain HTTP on the home LAN** for reliability, so cleartext is
permitted in `network_security_config.xml`. The PC address is typed by the
user, so it cannot be pinned there; the app only ever connects to that one
paired address. Traffic, including the token, is not encrypted: use it on
your own home Wi-Fi only, never port-forward the agent, and never pair on
untrusted networks. The phone can only send the agent's fixed action ids —
never commands, paths, or arguments. Responses are validated and clamped
at the boundary (`net/JsonParsing.kt`).

## Building

Needs JDK 21, Gradle 9.8.2, and the Android SDK (platform 36). From a
fresh clone, in this `android/` directory:

```sh
gradle testDebugUnitTest lintDebug assembleRelease
```

The release build is minified and resource-shrunk. In v0.1 it is signed
with the debug key because it is a personal sideload, not a store release,
so later personal builds install over it keeping the pairing. The APK is
at `app/build/outputs/apk/release/app-release.apk`.

Layout:

- `model` — protocol v1 shapes and the fixed action list.
- `net` — address validation, boundary JSON parsing, and the whole HTTP
  surface (no third-party HTTP library).
- `data` — the one paired PC in private storage.
- `util` — pure display formatting.
- `ui` — pairing, polling/reconnect, and the Home / System / Controls pages.
- Unit tests cover address and code validation, JSON parsing and clamping,
  and formatting.

## Known limits in v0.1

- HTTP, not HTTPS (see above). No discovery: the address is typed once, and
  a new DHCP address means pairing again.
- Landscape only, one paired PC, no layout editor or custom widgets.
- The agent console window must stay open on the PC.
