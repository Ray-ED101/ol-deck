# ol. deck — Android panel (v0.3.4)

The phone half of ol. deck: a genuinely native Kotlin + Jetpack Compose
desk panel for a spare Android phone, paired over the home network to
ol-DeckAgent in `../agent`. Original code, written for this project; no
WebView, no account and no telemetry. The only service it can ever talk
to besides the paired PC is GitHub's public API, and only for a public
repository the user typed into settings (blank by default; see below).

On first run the app asks for your first name once, in portrait, stores it
only on the phone, and shows the panel as "<name>. deck". Pairing is also
portrait; the panel itself is landscape.

## What it shows

The pages swipe in the order System, Home, Controls, opening on Home in
the middle. There are no navigation buttons; three dots under the grid
only say which page is showing, and the grid keeps the height the old
pill took.

- **System** — CPU history chart, memory, fixed drives with their real
  used and total sizes (three, plus a "+N more" count), network and ping,
  and top processes ranked by CPU or by RAM. The sort is tapped in the
  card and stored at once; RAM is the agent's own memory ranking, and
  against an older agent that does not rank it there is no RAM option
  rather than a re-sorted CPU list pretending to be one. No network or
  GPU sort is offered until the PC can report one honestly.
- **Home** — local clock and date, PC uptime, CPU with its history
  sparkline, memory, network down/up and ping with a history sparkline,
  now playing (or an honest "Nothing playing") with media keys and a
  progress bar when the PC reports a timeline, exactly four shortcuts
  chosen and ordered in settings from the fixed catalogue below (Chrome /
  VS Code / Files / Lock PC by default), and the PC volume slider with its
  real output device.
- **Controls** — big buttons with drawn generic icons (no product logos)
  for exactly eight of the agent's fixed actions, chosen in settings from
  Chrome, Brave, Edge, VS Code, Files, Premiere, Photoshop, Notepad,
  Calculator, Task Manager, Settings, Mute, Lock PC, Sleep PC and Display
  Off, in the order the user puts them in. The default is the original eight
  (Chrome, VS Code, Files, Premiere, Task Manager, Settings, Mute, Lock
  PC). Apps the PC does not have — or an agent too old to report them —
  can still be chosen and stay visible but disabled. There is no shutdown
  or restart.
- **Header** — connection state, this phone's own battery percentage with
  a charging bolt (hidden when Android reports no battery), the settings
  gear, and Unpair.

The Home and System CPU histories are on a fixed 0-100 scale with faint
25/50/75 lines, never auto-scaled. Now playing shows the real cover art when the agent
has it: state carries only an artwork id, the image is fetched once when
that id changes (capped at 2 MiB, decoded downsampled), and an older
agent, a missing cover or a corrupt image simply keeps the gradient and
music note. Memory and storage are coloured by how full they are — green
memory or accent storage below 75%, amber from 75% to 89%, red from 90%,
on the percentage actually shown — while CPU stays blue. Top processes
read as the apps people know (Chrome, VS Code, WhatsApp; unknown names
keep their own), with one decimal under 10% CPU. A muted PC says
so: the Home volume card shows "Muted" with a dimmed slider track, and the
Controls tile becomes a highlighted Unmute, and the Home speaker icon
itself is the mute/unmute tap target. Lock PC, Sleep PC and Display Off
ask for confirmation before anything is sent. The now-playing progress
bar appears only for a real timeline, interpolates a playing track
between polls, and seeks — one request on
finger-lift, pager held still exactly as for volume — only when the PC
says the app accepts it; otherwise it is a plain display bar with no
thumb. When the PC reports two or more media
sessions, a small layers switch with their count floats over the
now-playing header's empty right end — no layout room taken, the card and
grid unchanged, and one session or an older agent leaves the card exactly
as shipped. It opens a picker: Auto (follows what's playing, stays when
paused) and each session's app, title and artist, and playing or paused.
The check is the choice — Auto carries it while the mode is Auto, with the
session Auto landed on marked "Showing", and a pinned session carries it
itself. Picking sends only the opaque id the agent issued, or a JSON null
for Auto, clears the old session's play/pause and seek graces, and
refreshes at once with the usual follow-up; the new track, timeline and
artwork are the PC's next report, never invented from the picker, and a
session that has just ended is refused in the PC's own words and refreshed
away. Ping reads "Ping 12 ms", or a dash when the PC has no measurement
or predates it. CPU or memory at the chosen level (90% by default, or 80%, 95% or off)
continuously for 30 seconds raises one compact, dismissible pill (no
sound, vibration or notification); dismissed stays hidden until that
level falls five points below where it raised,
and a disconnect forgets the clock.

The header gear opens panel settings as a full-screen portrait screen:
the phone turns upright, the panel stays composed underneath with its
page, connection and polling intact, and Save, Cancel or Back returns
to it. Stored only on the phone: first name (the same validation as
first run), appearance (accent colour, Black / Soft dark / OLED minimal
theme, card corners, text size — resolved once into design tokens in
`ui/DeckTheme.kt`, warning colours never themed), start page (applied
next launch), header battery/PC-name/connection toggles, idle dimming
off or 1/5/10/15 minutes with a dim level, the sustained-load alert
level, 12- or 24-hour clock with optional seconds and date, the four
Home shortcuts and the eight Controls tiles, and the optional GitHub CI
repository with a show/hide toggle that keeps the repository and stops
the fetching while hidden. Every customization default is the shipped
panel, unknown stored choices fall back to it, and appearance applies
on Save like the rest of the draft. v0.3.3 was Android-only; the v0.3.4
media-source switch needs the v0.3.4 agent to report the sessions, and
against an older one it simply never appears. Each picker disables the rest at its full count, marks apps
not on the PC, numbers the chosen tiles, orders them with up/down arrows,
and can reset to its default. Removing a tile keeps the rest in their
relative order and a new pick is appended. Everything in settings is a
draft until Save; the top-processes sort is tapped in its card instead and
stored at once, so cancelled settings never takes it back. Unknown stored
tile ids are dropped safely, a selection that is not exactly the right
number of real tiles returns to its default whole, and a Controls selection
stored before reordering keeps the catalogue order it was written in.

GitHub CI is off unless a public "owner/repo" is typed in; no repository
is built in. The phone then asks
`https://api.github.com/repos/{owner}/{repo}/actions/runs?per_page=1`
directly over HTTPS at most every 5 minutes, unauthenticated and with no
token — so GitHub sees the phone's network address and the repository
asked for, and only public runs can show. The Clock card gains one
compact line (status dot, repository, result, branch and age). Offline,
rate-limited, renamed, private or malformed replies keep the last answer
or show nothing; the panel never depends on GitHub.

The volume slider is drawn for this panel (rounded track, round thumb, the whole
card width touchable); tapping it sets that level and dragging follows
the finger.

Swipe left or right to change panels; the dots are not buttons. Touching the
volume slider or the seek bar temporarily disables pager scrolling so
those drags do not change panels. Volume requests are coalesced while dragging: at most one is
in flight, stale pending levels are replaced, and the final level is always
sent.

State polls on a steady one-second period (ticks start a period apart,
not a request plus a period apart). A tap does not wait for the next tick:
play/pause and mute icons change with the finger, the volume and seek bars
stay where the finger left them through stale polls until the PC reports
them, the track changes, the request is refused or a short grace runs out,
and every tapped control lights until the PC answers. A successful action
fetches state at once plus one follow-up 400ms later for a PC that needs a
moment to report a media change (a finished volume drag fetches once);
one gate keeps the poll and those refreshes to a single fetch at a time
with at most one more queued, and nothing polls hard beyond that. Next and
previous invent no track while waiting. A sleeping PC or dropped Wi-Fi
becomes a clear disconnected screen with retry and unpair, and recovers by
itself. There is no sample or fake data anywhere in the real app.

Left alone for the chosen time (five minutes by default, or off), the
panel dims itself — very dim, not black — while polling carries on and
the screen stays on. The first touch only wakes it: that tap, swipe or
slider drag is swallowed whole before the panel sees it, so it can never
trigger the control underneath, and the next touch works normally. Any
touch resets the timer, and a new dim time runs in full from when it is
saved. The first name and pairing screens never dim, and neither does
the panel while settings, a confirmation or the media-source picker is open.

## Pairing and security limits

Run `ol-DeckAgent.exe` on the PC. The portrait pairing screen has separate
IP address and port boxes (8767 is filled in) plus the 6-digit code, which
is valid for 10 minutes. Too many wrong codes lock pairing for a while;
the screen shows the agent's own message, seconds included. The address and token live in the app's private
storage with backups disabled; unpairing revokes the token on the PC when it
can be reached and always forgets it on the phone. After unpairing, only the
last IP address and port are prefilled — never the code or token.
Authenticated requests also carry the phone's model name (printable ASCII,
at most 64 characters) so the PC can name the pairing. If the PC removes
this phone, the next authenticated request is refused with 401: the app
stops retrying, forgets the token, and returns to pairing — first name
and last IP and port kept — saying the phone was removed on the PC. A
network failure is never treated that way; a sleeping PC keeps its
pairing.

The app uses **plain HTTP on the home LAN** for reliability, so cleartext is
permitted in `network_security_config.xml`. The PC address is typed by the
user, so it cannot be pinned there; apart from the optional GitHub API
line above (HTTPS, no token, nothing about the PC), the app only ever
connects to that one paired address. LAN traffic, including the token,
is not encrypted: use it on
your own home network only, never port-forward the agent, and never pair on
untrusted networks. The phone can only send the agent's fixed action ids,
a volume level, a seek position, or an opaque media-session id the agent
itself issued (or null for Auto) — never commands, paths, or other
arguments. Responses are validated and clamped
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
v0.2.1 through v0.3.4 APKs are signed with the same key as v0.2, so they install
over it and keep the pairing. The package
remains `com.rayed.deck`. The APK is at
`app/build/outputs/apk/release/app-release.apk`. The launcher icon is an
adaptive vector XML icon; no binary icon is stored in the repository.

Layout:

- `model` — protocol v1 shapes and the fixed action list.
- `net` — address validation, volume-request coalescing, the one-fetch
  state refresh gate and poll cadence, artwork id
  validation, fetch decision, byte cap and downsampling maths, boundary
  JSON parsing, the agent HTTP surface, and the separate optional GitHub
  CI fetch (no third-party HTTP library anywhere).
- `data` — first name, the one paired PC, last address, and panel
  settings in private storage.
- `util` — pure first-name validation, display formatting, usage colour
  thresholds, process names, idle-dimming rules, slider and media
  timeline maths, settings and ordered picker rules, page order and dots,
  optimistic tap reconciliation, media-source switch and picker marks,
  process sorts, the phone battery, and the
  sustained-load alert, customization choices, and screen orientation.
- `ui` — first-name and pairing screens, polling/reconnect, idle
  dimming, artwork fetching and decoding, the portrait settings screen, design tokens, swipeable
  System / Home / Controls pages, hand-drawn Canvas icons, the custom
  volume slider and seek bar, and the compact header.
- Unit tests cover separate IP/port and code validation, prefill migration,
  first names, volume coalescing, JSON parsing and clamping (artwork ids
  the v0.3.1 fields, process rankings and v0.3.4 media sessions, older
  agents, unknown modes, bad entries and bounds included),
  formatting, usage
  thresholds, process display, idle dimming, artwork fetch decisions and
  caps, revoked pairings and lockout messages, device names, slider and
  seek maths, settings, the picker, clock styles, battery, sustained
  alerts with fake time, GitHub repository validation and run parsing, page
  order and dots, optimistic play/pause, mute, volume and seek
  reconciliation, the refresh gate and poll cadence, process ranking
  fallback, tile order, migration and Home shortcut validation, and
  customization defaults, stored-choice fallback, start page, dim and
  alert levels, portrait/landscape mapping, and the media switch showing
  only for two or more sessions, Auto/showing/pinned marks, the select
  body (opaque id or a real JSON null) and refused-selection messages.

## Known limits in v0.3.4

- HTTP to the PC, not HTTPS (see above). No discovery: the address is
  typed once, and a new DHCP address means pairing again.
- One paired PC. The grids are fixed in shape: four Home shortcuts and
  eight Controls tiles from the fixed catalogue, ordered with arrows, with
  no layout editor or custom widgets. Top processes rank by CPU or RAM
  only.
- The agent must be running on the PC, though its window can be hidden in
  the tray. Against an older agent the new tiles stay disabled and ping,
  device name, the media timeline and the RAM process sort simply do not
  appear.
- Media progress, seeking and the list of media sources depend on what
  the playing Windows apps report; an app Windows does not expose as a
  media session cannot be picked. GitHub CI covers one public repository,
  with no sign-in.
