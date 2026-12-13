# ol. deck — Android panel (v0.2.1)

The phone half of ol. deck: a genuinely native Kotlin + Jetpack Compose
desk panel for a spare Android phone, paired over the home network to
ol-DeckAgent in `../agent`. Original code, written for this project; no
WebView, no cloud, no account, no telemetry.

On first run the app asks for your first name once, in portrait, stores it
only on the phone, and shows the panel as "<name>. deck". Pairing is also
portrait; the panel itself is landscape.

## What it shows

- **Home** — local clock and date, PC uptime, CPU with its history
  sparkline, memory, network down/up with a history sparkline, now playing
  (or an honest "Nothing playing") with media keys, Chrome / VS Code /
  Files / Lock PC shortcuts, and the PC volume slider.
- **System** — CPU history chart, memory, fixed drives with their real
  used and total sizes, network, top processes.
- **Controls** — big buttons with drawn generic icons (no product logos)
  for the agent's fixed actions only: Chrome, VS Code, Files, Premiere,
  Task Manager, Settings, Mute, Lock PC. Apps the PC does not have stay
  visible but disabled.

Memory is coloured by how full it is — green below 75%, amber from 75% to
89%, red from 90% — on both pages, while CPU stays blue. A muted PC says
so: the Home volume card shows "Muted" with a dimmed slider track, and the
Controls tile becomes a highlighted Unmute. Lock PC, from Home or
Controls, asks for confirmation before anything is sent. The volume
slider is drawn for this panel (rounded track, round thumb, the whole
card width touchable); tapping it sets that level and dragging follows
the finger.

Swipe left or right, or use the bottom pill, to change panels. Touching the
volume slider temporarily disables pager scrolling so a volume drag does not
change panels. Volume requests are coalesced while dragging: at most one is
in flight, stale pending levels are replaced, and the final level is always
sent.

State polls about once a second. A sleeping PC or dropped Wi-Fi becomes a
clear disconnected screen with retry and unpair, and recovers by itself.
There is no sample or fake data anywhere in the real app.

## Pairing and security limits

Run `ol-DeckAgent.exe` on the PC. The portrait pairing screen has separate
IP address and port boxes (8767 is filled in) plus the 6-digit code, which
is valid for 10 minutes. The address and token live in the app's private
storage with backups disabled; unpairing revokes the token on the PC when it
can be reached and always forgets it on the phone. After unpairing, only the
last IP address and port are prefilled — never the code or token.

The app uses **plain HTTP on the home LAN** for reliability, so cleartext is
permitted in `network_security_config.xml`. The PC address is typed by the
user, so it cannot be pinned there; the app only ever connects to that one
paired address. Traffic, including the token, is not encrypted: use it on
your own home network only, never port-forward the agent, and never pair on
untrusted networks. The phone can only send the agent's fixed action ids —
never commands, paths, or arguments. Responses are validated and clamped
at the boundary (`net/JsonParsing.kt`).

## Building

Needs JDK 21, Gradle 9.8.2, and the Android SDK (platform 36). From a
fresh clone, in this `android/` directory:

```sh
gradle testDebugUnitTest lintDebug assembleRelease
```

The release build is minified and resource-shrunk. It is signed with the
local debug key because it is a personal sideload, not a store release.
Android only allows an in-place update when the signing key is the same;
the supplied v0.2 APK uses a different debug key from the supplied v0.1 APK,
so that upgrade requires uninstalling v0.1 and pairing again. The supplied
v0.2.1 APK is signed with the same key as v0.2, so it installs over v0.2
and keeps the pairing. The package
remains `com.rayed.deck`. The APK is at
`app/build/outputs/apk/release/app-release.apk`. The launcher icon is an
adaptive vector XML icon; no binary icon is stored in the repository.

Layout:

- `model` — protocol v1 shapes and the fixed action list.
- `net` — address validation, volume-request coalescing, boundary JSON
  parsing, and the whole HTTP surface (no third-party HTTP library).
- `data` — first name, the one paired PC, and last address in private
  storage.
- `util` — pure first-name validation, display formatting, memory colour
  thresholds, and volume-slider position math.
- `ui` — first-name and pairing screens, polling/reconnect, swipeable
  Home / System / Controls pages, hand-drawn Canvas icons, the custom
  volume slider, and the compact header.
- Unit tests cover separate IP/port and code validation, prefill migration,
  first names, volume coalescing, JSON parsing and clamping, formatting,
  memory thresholds, and slider math.

## Known limits in v0.2.1

- HTTP, not HTTPS (see above). No discovery: the address is typed once, and
  a new DHCP address means pairing again.
- One paired PC, no layout editor or custom widgets.
- The ol-DeckAgent window must stay open on the PC.
