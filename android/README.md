# ol. deck — Android panel (v0.6.1)

The phone half of ol. deck: a genuinely native Kotlin + Jetpack Compose
desk panel for a spare Android phone, paired over the home network to
ol-DeckAgent in `../agent`. Original code, written for this project; no
WebView, no account and no telemetry. The only service it can ever talk
to besides the paired PC is GitHub's public API, and only for a public
repository the user typed into settings (blank by default; see below).

v0.6.1 is a beta build, not a stable release, and updates both
sides together: any card or tile on any page any number of times, and
note bullets, on top of v0.5.1's command tiles, v0.5's PC editor sync
and v0.4.2's stress colours and sustained-load alert. Internal ids and
the codec shape and version are unchanged. Against an older agent a
duplicate or cross-page layout is refused whole and kept untouched on
the phone (below), and older tiles and sync degrade as they did before.
The v0.6.1 Compose changes are tested and built locally, not yet
runtime tested.

On first run the app asks for your first name once, in portrait, and
shows the panel as "<name>. deck"; the name is part of the config the
paired PC's editor syncs. Pairing is also
portrait; the panel itself is landscape.

## What it shows

The pages swipe in the order System, Home, Controls, opening on Home in
the middle. What follows is the shipped default panel; the editor can
put any tile kind on any page, duplicates included. There are no navigation buttons; three dots under the grid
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
  progress bar when the PC reports a timeline, four shortcuts
  chosen on the card in the layout editor from the fixed catalogue below (Chrome /
  VS Code / Files / Lock PC by default), and the PC volume slider with its
  real output device.
- **Controls** — big buttons with drawn generic icons, the PC's real
  program logos, or images picked on the phone (none bundled).
  It starts as the original eight fixed actions, but the editor can remove,
  resize and add tiles freely, so it is no longer exactly eight. The fixed
  catalogue is Chrome, Brave, Edge, VS Code, Files, Premiere, Photoshop,
  Notepad, Calculator, Task Manager, Settings, Mute, Lock PC, Sleep PC and
  Display Off, beside custom stat, note, PC app and command tiles. Apps the
  PC does not have stay visible but disabled. There is no shutdown or
  restart.
- **Header** — connection state, this phone's own battery percentage with
  a charging bolt (hidden when Android reports no battery), the settings
  gear, and Unpair.

The Home and System CPU histories are on a fixed 0-100 scale with faint
25/50/75 lines, never auto-scaled. Now playing shows the real cover art when the agent
has it: state carries only an artwork id, the image is fetched once when
that id changes (capped at 2 MiB, decoded downsampled), and an older
agent, a missing cover or a corrupt image simply keeps the gradient and
music note. Memory and storage are coloured by how full they are — green
memory or accent storage below 75%, the chosen warning colour from 75%
to 89% and critical colour from 90% (amber and red until changed), on the
percentage actually shown. The CPU graph colours only the pieces of its
history at those levels, split at the interpolated crossings; the network
graph stays the accent, having no stress scale. A sustained CPU/memory
alert plays the phone's default notification sound once per episode and
dismisses itself after 10 seconds; silent or vibrate mode stays quiet. Top processes
read as the apps people know (Chrome, VS Code, WhatsApp; unknown names
keep their own), with one decimal under 10% CPU. A muted PC says
so: a volume card shows "Muted" with a dimmed slider track, a mute
tile becomes a highlighted Unmute, and the volume speaker icon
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
to it. Stored on the phone and synced with the paired PC: first name (the same validation as
first run), appearance (accent colour, Black / Soft dark / OLED minimal
theme, card corners, text size — resolved once into design tokens in
`ui/DeckTheme.kt`, the warning and critical stress colours included —
presets, RGB sliders or #RRGGBB, each with a reset), start page (applied
next launch), header battery/PC-name/connection toggles, idle dimming
off or 1/5/10/15 minutes with a dim level, the sustained-load alert
level, 12- or 24-hour clock with optional seconds and date, and the optional GitHub CI
repository with a show/hide toggle that keeps the repository and stops
the fetching while hidden. Every customization default is the shipped
panel, unknown stored choices fall back to it, and appearance applies
on Save like the rest of the draft. v0.3.3 was Android-only; the v0.3.4
media-source switch needs the v0.3.4 agent to report the sessions, and
against an older one it simply never appears.

**Edit layout** in Settings turns the phone landscape over the frozen last
report (honest shells while the PC is away). Every page is a 48x24 grid of
tile instances placed by a pure engine (`util/PanelLayout.kt`): drag into
empty cells, or onto another tile to swap at each card's own size — the
shapes trade places, never the contents inside fixed rectangles. The two
cards alone are searched first, nearest the area each is trading into; a
contiguous row or column band with no gaps is the one bounded reflow, its
cards between shifting in the same span; anything a full page cannot hold
at those sizes (Clock onto Media, say) snaps back with the reason, never
a push cascade or compaction. Ghosts show the kept shapes before the
finger lifts. Resize clamps at the grid, the kind's limits and the
first neighbour; remove/add, undo, reset a page or all, Done saves and
Cancel/Back drops the draft. Cards cannot fire under the editor's one
gesture layer, dimming is held, and adaptive cuts follow measured size
(artwork caps then drops, Clock loses CI and uptime, fewer process and
drive rows, no volume device name). Add tile configures before first-fit
placement, and always offers the full catalogue: the 12 built-in cards
(Clock, CPU, Memory, Network, Now playing, Shortcuts, Volume, CPU
history, Memory (detailed), Storage, Network (large) and Top processes -
the parenthetical words only distinguish catalogue and inspector labels;
placed titles stay plain), an action with a label, a drawn icon or a logo
picked on the phone, a stat (CPU, memory, network, ping, phone battery,
uptime, chosen drive; a graph only where real history exists and a meter
only where a real whole does), a bounded local note, a PC app by opaque
id, or a command by opaque id. All 17 kinds are valid on every page,
duplicates of every kind included, adding never removes a catalogue
entry, and instances keep unique ids and independent configuration -
Compose keys follow the instance, the Shortcuts sheet edits the selected
card, and duplicate volume and seek cards keep their own drag state.
Overlap, grid, size, config and security rules are unchanged, as are
defaults, reset and migration. Grid space is the practical limit: 48x24
with an 8x8 minimum holds at most 18 tiles a page, below the 32-a-page
validation safety bound; 24 PC apps, 24 custom hotkeys beside the 12
built-in shortcuts, four distinct actions within one Shortcuts card and
a 140-character note still bound the registries and text. Note entry is
multiline and the raw text is preserved: a line exactly beginning "- "
renders as a bullet with a hanging indent, ordinary, blank, "-x" and "-"
lines unchanged, subtitle overrides as before, and a long note in a
small tile clips at the card edge. A Shortcuts card's four are re-chosen
on that card, and a selected action, PC app or command tile's **Logo…**
picks, replaces or removes
its image; other custom config is still removed and re-added to change.
A PC app tile shows the program's real logo by default — one bounded PNG
asked for by opaque id once per app, not on a poll (`net/PcAppIcons.kt`),
the generic drawing for an older agent, a missing icon or junk — and a
picked image overrides it. Picking uses the system photo picker, so no
storage permission: the image is copied into private storage
centre-cropped square at logo size under an opaque id
(`data/TileLogoStore.kt`), the layout stores only that id, and a missing
or corrupt file falls back to the usual icon. Stat and note tiles and
the Shortcuts card's small drawings have no custom logo.
A command tile runs a command set up on the PC only — a built-in Windows
shortcut (a screenshot or a recording, say) or a custom hotkey stored
agent-side. The phone's add sheet lists what the agent offers, the tile
saves only the opaque 32-hex id, its PC label and a display detail such as
"Win+Shift+S", a drawn icon (camera, record, keyboard, clipboard, desktop
and search joined the set) or a picked logo, and any renamed text; a tap
sends the id alone, with no body, and runs at once with the agent's own
message as the feedback. There is no confirmation — these are shortcuts.
An agent too old for the route, a PC that could not be asked and a command
removed there leave the tile visible and dimmed with that state on it, and
a tap says why in words rather than sending anything; a refusal is the
agent's words, never a success nobody reported. No shell text, path,
argument or hotkey spelled out on the phone has a field to arrive in.
Layouts are one versioned JSON string apart from settings
(`data/LayoutCodec.kt`), validated per page so a corrupt page falls back
alone, and the old picker selections migrate into the first layout.

The PC editor and the phone exchange one config document — first name,
the whole layout, and every panel setting, capped at 256 KiB both ways
— a safety bound above the largest valid document, pending copy
included (`data/PanelConfig.kt`). The phone is the initial source of truth: it
uploads what it has on arrival and whenever its document's hash moves,
checking about every two seconds beside the state poll, and the editor
edits that. An editor save comes back pending and applies whole — name,
layout and settings together, appearance and dim and alert levels live,
start page next launch — then is acknowledged; while Settings or the
layout editor is open on the phone it waits until the screen closes.
A pending save was conflict-checked when it was saved and the protocol
cannot refuse one, so a phone edit made since is superseded visibly
rather than deadlocking sync. A document that does not validate entire
(a real name, all three pages valid, every setting present and known,
plain #RRGGBB colours) is never applied or acknowledged and can never
wipe the pairing, layout or settings. The sync mark — revision and
hash, apart from the settings — belongs to one PC address and goes with
unpairing. The editor can rename every tile's title and subtitle and the
Shortcuts buttons, and choose a custom accent colour; live measurements,
the time, a song and artist, process and drive names, and honest
unavailable states are never overridden, and picking a preset accent on
the phone clears the custom one while an unrelated Save keeps it.
Update both sides to v0.6.1 together. An older agent 400s a duplicate
or cross-page upload (or one past its old 64 KiB cap) whole: the phone
keeps its local layout untouched and re-offers only on change or
restart, though a pending old PC editor save could supersede phone
duplicates, so do not leave one pending. A new agent queues a duplicate
edit whole and an older phone will not apply or acknowledge it, so it
stays queued. Nothing is silently dropped or trimmed. The 256 KiB cap
is sized from the worst valid document: 198,789 bytes synced beside
pending, agent-escaped (99,392 bytes uploaded), against 262,144.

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
a volume level, a seek position, an opaque media-session id, an opaque PC
app or command id the agent itself issued, or its own validated panel
config — never shell text, paths, hotkeys, or other arguments. Commands
are created and chosen on the PC; the phone can only name one the agent
already offered. Responses are validated and clamped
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
v0.2.1 through v0.6.1 APKs are signed with the same key as v0.2, so they install
over it and keep the pairing. The package
remains `com.rayed.deck`. The APK is at
`app/build/outputs/apk/release/app-release.apk`. The launcher icon is an
adaptive vector XML icon; no binary icon is stored in the repository.

Layout:

- `model` — protocol v1 shapes and the fixed action list.
- `net` — address validation, volume-request coalescing, the one-fetch
  state refresh gate and poll cadence, artwork id
  validation, fetch decision, byte cap and downsampling maths, PC icon
  caps, PNG check and fetch decision, boundary
  JSON parsing, the agent HTTP surface, and the separate optional GitHub
  CI fetch (no third-party HTTP library anywhere).
- `data` — first name, the one paired PC, last address, panel
  settings, the versioned layout, the synced config document, its pure
  conflict decision and sync mark, and picked tile logos in private storage.
- `util` — pure first-name validation, display formatting, usage colour
  thresholds, process names, idle-dimming rules, slider and media
  timeline maths, settings, the pure layout engine, page order and dots,
  optimistic tap reconciliation, media-source switch and picker marks,
  process sorts, the phone battery, and the
  sustained-load alert, customization choices, and screen orientation.
- `ui` — first-name and pairing screens, polling/reconnect, idle
  dimming, artwork fetching and decoding, the portrait settings screen, the landscape layout editor and grid, design tokens, swipeable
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
  body (opaque id or a real JSON null), refused-selection messages, layout
  defaults and migration, kept-shape swaps, row/column reflow, refused cross-row and glancing
  drags, edges, resize clamps,
  first-fit and no-room, safe custom configs, codec round trip and
  corrupt-page fallback, PC app and command list parsing (bounds, junk,
  duplicates and the forty-command cap), command tile ids, label and
  detail bounds, stray fields dropped both ways, storage and synced
  round trips, logo ids and codec
  compatibility, PNG signatures, the PC icon fetch decision, and editor
  sync: the exact document shape and round trip, atomic refusal,
  pending/deferred/invalid/rollback decisions, old-agent degradation,
  renamed-text limits and precedence, custom-accent contrast,
  unrestricted placement and duplicates of every kind, the full
  catalogue, note bullets and the worst-case config size.

## Known limits in v0.6.1

- HTTP to the PC, not HTTPS (see above). No discovery: the address is
  typed once, and a new DHCP address means pairing again.
- One paired PC. The editor moves, swaps and reflows one band, with no templates,
  import/export, wallpapers, unlimited pages or dragging a tile
  directly between pages (any kind can be added on any page instead,
  duplicates included, at most 18 tiles a page fitting the grid); a full
  page must shrink or remove a neighbour before a tile grows, and a swap
  no placement or band can hold at the cards' own sizes is refused.
  Custom tile config is chosen when added (Shortcuts and a launch tile's
  logo excepted), a PC icon is cached for the session rather than on
  disk, and top processes rank by CPU or RAM only. No GPU, per-app
  volume, HTTPS/QR, discovery or installer yet. Editor sync is one
  document with no merge: a pending PC save supersedes a phone edit made
  since it was saved, and text can be renamed in the PC editor, not yet
  on the phone. A command tile keeps the label and detail saved with it
  until it is re-added or the PC editor saves it again, and an older phone
  does not know the COMMAND kind, so a page holding one falls back whole
  on that version. A long note clips at a small tile's edge rather than
  scrolling, and mixed v0.6.1/older versions keep duplicate layouts
  whole but unsynced or queued, as above.
- The agent must be running on the PC, though its window can be hidden in
  the tray. Against an older agent the new tiles stay disabled and ping,
  device name, the media timeline and the RAM process sort simply do not
  appear.
- Media progress, seeking and the list of media sources depend on what
  the playing Windows apps report; an app Windows does not expose as a
  media session cannot be picked. GitHub CI covers one public repository,
  with no sign-in.
