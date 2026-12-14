# ol-DeckAgent — Windows agent (v0.6.1)

A small windowed program that runs on the Windows 10/11 PC and serves the
ol. deck Android panel over the home network: live CPU / memory / network /
disk / process stats, volume and media controls (every media session, a
pinned or automatic selection, track position and seek included), a fixed
set of app and PC controls, the programs the person at the PC chose for the
phone's own tiles, and command tiles: fixed Windows shortcuts and hotkeys
made at the PC. Original code, written for this project.

v0.6.1 is a beta build, not a stable release, and updates both
sides together. In v0.6.0 the whole interface - main window, editor and
every dialog - moved from WinForms to code-only WPF, with
work-area-clamped windows, scrolling content and tested column rules
instead of fixed pixels that clipped their own buttons; real-PC
screenshots proved that WPF agent renders modern and dark with the real
layout, logos and sync. v0.6.1 answers its feedback: the PAGE selector's
third button says "Control" on one line, any card or tile can be placed
anywhere any number of times, and a note line beginning "- " becomes a
bullet. Internal ids, the codec shape and its version and the stores are
unchanged; the v0.6.1 WPF changes are cross-compiled and tested off the
PC, not yet runtime tested.

## Running it

Run `ol-DeckAgent.exe` on the PC. No install, no admin rights. Its window
shows:

- the PC name and version,
- the primary **IP address** and **port** as separately labelled values,
  with **Copy IP** and **Copy IP:port** buttons, a warning when that
  connection is set to Public, and other local addresses smaller and
  labelled by adapter,
- a large 6-digit pairing code and its countdown — or, instead of a code,
  that it has expired or that pairing is locked and for how much longer,
- every paired device by name, whether it is connected now or when it was
  last seen, when it paired, and a **Remove** button for each,
- an **Edit layout** button for a paired phone's synced panel (below) —
  PC apps and command hotkeys are managed inside the editor, in their own
  sections of its tile library,
- a **Start with Windows** toggle and a **Copy diagnostics** button,
- **New code (Ctrl+R)**, **Hide to tray** and **Quit agent** buttons.

The adapter with a default gateway is shown first. A VPN with its own
gateway can still be selected on some machines, which is why the other
labelled addresses remain visible.

On the phone, join the same home network (the PC may be on Ethernet), open
ol. deck, and enter the IP address, port and code. If Windows Firewall asks,
allow **Private** networks only, and make sure the PC's active Ethernet or
Wi-Fi connection is itself set to Private, not Public — a Public profile
blocks the phone even when the agent is allowed on Private networks. That
was this project's first real pairing failure, so the window now says it out
loud: the chosen adapter's own category is read from the Windows Network
List Manager (a VPN on Public beside a Private home connection is not
warned about), and a Public connection gets a plain explanation and a
button that opens Windows network settings. The agent never changes the
category itself — deciding a network is trusted is the PC owner's call —
and if Windows will not say, there is no warning rather than a guessed one.

Pairing codes are valid for **10 minutes** and work once. Click **New code**
or press **Ctrl+R** to generate a replacement; the old code stops working
immediately. An expired code is not silently renewed: the window says it has
expired and someone at the PC must generate a new one.

Five wrong codes invalidate the code that was showing and **lock pairing**
for a minute; every further lockout doubles, up to 15 minutes, and only a
successful pairing resets that escalation. While locked, no code pairs —
not the old one, not the replacement waiting behind the lockout — attempts
neither count nor extend the lockout, the window shows the lockout and its
countdown instead of a code, and health reports pairing unavailable. When
the lockout runs out, the replacement code appears with its full 10 minutes
starting then. **New code at the PC clears a lockout at once**, because
physical access to the machine is what pairing is trying to prove; it does
not reset the escalation, so the next lockout is still the longer one.

Closing the window (the X button, Alt+F4, or **Hide to tray**) only hides it
to the system tray; the agent keeps serving the phone. Double-click the tray
icon to bring the window back, or right-click it for **Open**, **New code**,
**Start with Windows** and **Quit**. **Quit** — in the tray menu or as
**Quit agent** in the window — is what actually stops the server. Launching
the executable while the agent is already running just shows the running
copy's window instead of starting a second one. If port 8767 is held by
another program, or startup otherwise fails, the agent shows a visible error
message.

`ol-DeckAgent.exe --quit` asks the running copy in this signed-in session
to stop cleanly — server stopped, state flushed, tray icon removed — waits
up to ten seconds for it to be gone, and starts nothing. Exit code 0 means
no agent is running afterwards, including when none was; 1 means one is
still there (a dialog nobody has answered, say), and nothing is
force-killed. That is the contract a future installer needs before
replacing the executable, and it works by hand today. It is reachable only
from this PC's command line: no endpoint, and nothing the phone can send,
reaches it.

A short rotating log lives in `%LOCALAPPDATA%\RayedDeck\logs`: starts,
stops, pairing outcomes, setup warnings and failures, at most 256 KB a file
and three files, routine polls never logged. **Copy diagnostics** puts the
version, Windows version, port, uptime, paired-device and PC-app counts,
auto-start state, network category and the recent log on the clipboard.
Codes, tokens, authorization headers, track titles and artists, device and
PC names, addresses, and program locations or labels are never logged and
have no field in the report; a redaction pass over every log detail is a
second line of defence, and a log that cannot be written never takes the
agent down.

**Start with Windows** is off until you turn it on. It writes one per-user
Run-key value (no admin rights, no service) that starts the current
executable with `--tray`, so signing in brings the agent up hidden in the
tray. If you move the executable afterwards, the toggle reads unchecked
again — turn it on once more and it writes the new path.

Removing a paired device asks first, then revokes its token immediately:
that phone can no longer reach the PC until it pairs again with a new code.
This is also how stale entries go away — reinstalling the phone app and
pairing again leaves the old pairing behind, listed with when it was last
seen (pairings from before v0.3 that have not made contact since say "Not
seen since the update"). Existing pairings survive the upgrade untouched;
the store only gains a stable id and last-seen time per device.

## PC apps for the phone

**Add PC app…**, in the layout editor's PC apps section, is how the fixed
catalogue grows, and it grows only at the PC. The Windows file picker is filtered to program files (`.exe`),
shortcuts are not followed, the file is checked to be really there, and the
label starts from the program's own description (then its product name,
then its file name) and can be edited before anything is saved. Up to 24
programs, one entry per program — the phone can place a tile more than
once — each with **Rename** (tiles already on the phone keep working and
read the new name) and a confirmed **Remove** (its tile stops working; the
program is not uninstalled). There are no arguments, scripts, batch files,
PowerShell, shell commands or URLs, here or anywhere else in the agent;
the only shortcuts are the keyboard chords below.

The list lives in `%LOCALAPPDATA%\RayedDeck\custom-apps.json`, separate from
the pairing store, written write-then-move, and a change only lands in
memory once its file is written. A corrupt file is not silently wiped: the
original is kept beside it, the window says so, and apps can be added again;
a file that cannot be read or set aside makes PC apps unavailable for that
run rather than risking an overwrite. Each app gets a stable opaque id, 32
lowercase hex characters of randomness derived from nothing about the
program. The path exists only in that local file and the agent's memory:
the phone receives the id, the label and, by that id, the program's icon,
and no path appears in the protocol, the log, the diagnostics or an error
message.

A tile tap re-checks the file, then starts it directly — no shell verbs, no
file associations, no arguments, the program's own folder as its working
directory — as the signed-in user, unelevated. The limits are real ones,
said plainly rather than papered over: a program that demands administrator
rights is refused instead of prompting for elevation from a phone tap;
Store apps have no ordinary executable to pick and their execution aliases
may not start this way; a game may insist on its launcher or anti-cheat and
close or hand over to it; whether a second tap opens a second window or
finds the first is the program's own behaviour. A program that was
uninstalled or moved gets an honest refusal naming the label, and removing
and re-adding it at the PC is the fix.

A tile's logo is the executable's own first icon resource — the picture
Explorer shows for the program — asked of Windows at 256 pixels and served
as a PNG with its transparency, margins and all. It is deliberately not
the *associated* icon: that comes back at the system large-icon size,
normally 32 pixels, a blur stretched over a phone tile, and for a program
with no icon of its own it can be Windows' generic program picture, which
would be a made-up logo. Asking for the resource itself gives the
256-pixel picture where the program ships one, Windows' own resample
where its best is smaller — soft on a big tile, because the file holds
nothing sharper — and nothing at all where there is no icon resource, so
the phone falls back to its own tile instead of showing a generic icon as
if it were the program's. The PNG is capped at 256 pixels and 256 KiB,
stepping down in size rather than giving up on the rare icon too heavy at
full size, and an icon transparent in every pixel is no logo. Icons are
cached in memory only, one per app, against the executable's size and
last-write time: a rename keeps the picture, a program updated in place
is extracted again, a removed or missing one loses its entry at once, and
"no icon" is remembered against its stamp so it is not re-extracted on
every panel open. A replacement that preserved size and write time
exactly would keep the old logo until the agent restarts. Every extraction
failure — a corrupt resource, a locked file, a GDI+ refusal — is simply a
tile without a logo, never a failed request, and no icon request is
logged.

## Command tiles

A command tile sends one keyboard shortcut. The built-ins are fixed,
documented Windows chords, the same opaque id on every PC and every run:
region screenshot (Win+Shift+S), full screenshot (Win+Print Screen), Game
Bar (Win+G), start/stop recording (Win+Alt+R), recording microphone
(Win+Alt+M), Game Bar screenshot (Win+Alt+Print Screen), Task View
(Win+Tab), show desktop (Win+D), emoji panel (Win+.), clipboard history
(Win+V), Windows search (Win+S) and Windows settings (Win+I). The Game Bar
four need Game Bar enabled in Windows settings, and recording needs a game
or app window Game Bar will record. A tile always reports that the shortcut
was sent, never that a recording started or a screenshot exists, because
the agent cannot see either; Windows refusing the input — an administrator
program in front, usually, or the lock screen — is an honest refusal, and
every modifier is released whatever happened.

**New hotkey…** in the editor's Commands section makes up to 24 of your own:
a name, Win/Ctrl/Alt/Shift held in any combination, one key from a bounded
list (letters, digits, F1–F12, the navigation keys, common punctuation)
and a drawn icon, editable and removable there under the same id, so tiles
keep working. One chord only — no sequences, macros, typed text, programs,
paths or arguments have a field to arrive in. A bare typing key is refused
(F1–F12 and Print Screen may stand alone), as are Ctrl+Alt+Delete and
Win+L, which Windows does not accept from a program; Alt+F4, Shift+Delete
and Windows' own chords say what they will do and can still be saved,
because the person choosing is at their own machine. Commands are created
only at the PC: the phone receives ids, labels, the shortcut's words and an
icon name, a run request names an id and reads no body, and no command
definition is ever accepted from the phone. The hotkeys live in
`%LOCALAPPDATA%\RayedDeck\commands.json`, kept the same way as the other
stores — write-then-move, a corrupt original kept beside it, entries that
break the rules left out rather than pressed.

## The PC layout editor

**Edit layout** opens a paired phone's panel on the big screen. It edits a
real panel only: until a phone running the matching ol. deck has connected
and synced its document — name, three pages and settings, whole — the
button says so rather than inventing one. With several synced phones a
picker chooses, starting from the one heard from most recently.

The window is the phone in the middle, pages and a tile library in six
sections — **Cards**, **Actions**, **Stats**, **PC apps**, **Commands**
and **Notes**, one on screen at a time — on the left, and an inspector on
the right. The mouse speaks the phone editor's
language because Core mirrors its engine rule for rule: the same 48 by 24
grid, drag into empty cells to move, onto another card to trade places with
each card keeping its own size (the two-card placement search and the one
contiguous band reflow included), a red ghost and the reason when a swap
cannot fit, and a corner dot to resize, clamped at neighbours, the card's
limits and the grid. The PAGE selector's third button says "Control",
never wrapped, whole buttons wrapping at narrow widths instead; the
canvas page name, reset hint, Start page dropdown, validation error and
every phone label still say "Controls". The sections always offer the
full catalogue on every page, and adding never removes an entry: the 12
built-in cards (Clock, CPU, Memory, Network, Now playing, Shortcuts,
Volume, CPU history, Memory (detailed), Storage, Network (large) and Top
processes - the parenthetical words only distinguish catalogue and
inspector labels; placed titles stay plain), every fixed action, stats
(drives from this PC's real fixed drives), the PC apps chosen here —
added, renamed and removed in that section, real logos in the preview —
the commands above, and notes. All 17 kinds are valid on System, Home
and Controls, duplicates of every kind included, each with a unique
instance id and independent configuration; overlap, grid, size, config
and security rules, defaults, reset and migration are unchanged. Grid
space is the practical limit - 48 by 24 with an 8 by 8 minimum holds at
most 18 tiles a page, below the 32-a-page validation safety bound - and
the registry and text bounds remain: 24 PC apps, 24 custom hotkeys beside
the 12 built-in shortcuts, four distinct actions within one Shortcuts
card, a 140-character note. Note text is preserved raw; a line exactly
beginning "- " previews and renders as a bullet with a hanging indent,
ordinary, blank, "-x" and "-" lines unchanged, the preview bounded with
an ellipsis or clip and subtitle overrides as before. A
selected card's title and subtitle can be overridden (blank keeps its own
words), and its own settings edited after the fact: an action, label and
drawn icon; a PC app and label; a command, its label, shortcut words and
icon; a stat's metric, honest
styles and drive; a note's text; the Shortcuts card's four actions (choosing
one already there trades the places) and a label for each. **Appearance &
deck** carries the first name, accent presets plus a custom colour, warning
and critical colours (Windows' picker or `#RRGGBB`, an unusable hex never
applied), theme, corners, text size, start page, header toggles, clock,
idle dim, the sustained-usage alert and the optional public GitHub CI
repository. Undo, reset this page to the shipped defaults, revert the
draft, Delete, Escape and Ctrl+Z are there, and the status line says which
phone, whether it is connected, the synced revision, anything queued, and
whether the draft is unsaved. The preview is shapes, words and colours —
a CPU card says "Processor", never a number this window did not measure,
and the strip on usage cards is the three chosen colours, not a reading.

**Save to phone** queues a pending revision; it is not on the phone until
the phone applies and acknowledges it, and an offline phone simply applies
it when it connects. Reopening the editor amends the queued edit. If the
phone synced its own edit, or another edit is waiting, since the draft was
loaded, Save asks — reload the latest, overwrite it with this draft, or
cancel — and nothing is overwritten quietly in either direction. The
phone's own writes are held to the same rules in the store: a document only
lands on top of the revision it was based on, and not while a PC edit is
pending.

Two things stay the phone's alone. A logo picked on the phone never leaves
it: its tile shows a labelled "Phone logo" placeholder here, the opaque id
rides through every edit untouched, and the tile can be told to stop using
it, but picking a new logo is done on the phone rather than through an
upload. The settings' stored Controls and Home shortcut selections are
carried as synced; the tiles themselves are what the editor changes, and a
page reset uses those selections as the phone's reset does.

Configs live in `%LOCALAPPDATA%\RayedDeck\panel-configs.json`, one entry
per paired device under its stable non-secret id, written write-then-move,
a change landing in memory only once its file is written. Removing a device
or unpairing from the phone drops its config with the pairing. A corrupt
file is kept beside the store and each phone syncs again; a file that
cannot be read or set aside makes configs unavailable for the run rather
than risking an overwrite, and the window says which happened. Revisions
are logged; names, labels, notes and documents never are.

## Security limits — read this

- **Home network only. Never port-forward port 8767** or expose the agent to
  the internet. The agent uses plain HTTP on the LAN for reliability, so traffic
  (including the pairing code and token) is not encrypted; anyone already on
  your Wi-Fi could in principle observe it. That is the accepted trade-off
  for a home desk panel, not a design for untrusted networks.
- Pairing needs the 6-digit code shown on the PC screen. Codes are
  cryptographically random, expire after 10 minutes, and work once. Five
  wrong attempts invalidate the showing code and lock pairing for a minute,
  doubling on every further lockout up to 15 minutes until a pairing
  succeeds; a lockout refusal says only roughly how many seconds are left,
  never anything about the code. Attempts against an expired code do not
  mint a replacement or count towards a lockout. New code at the PC clears
  a lockout (physical access), without resetting the escalation.
- After pairing, the phone holds a 32-random-byte token. The PC stores only
  its SHA-256 hash (in `%LOCALAPPDATA%\RayedDeck\paired-devices.json`), so the
  file on disk cannot be replayed. The folder keeps its v0.1 name so the
  rename does not discard existing agent pairings. Unpairing from the phone
  or removing the device in the agent window revokes its token; deleting
  that file unpairs everything. Tokens and hashes are never shown in the
  window or sent over the protocol — devices are listed by a separate,
  non-secret id.
- The phone can only trigger the fixed action ids listed below, a volume
  level, a seek position, a media-session selection, and the opaque id of
  a program the person at the PC already chose (see PC apps above), to
  open it or to fetch its icon, and the opaque id of a built-in shortcut or
  a hotkey made at the PC (see Command tiles above). A custom-app or
  command request reads no body at all, so there is nowhere for a path, an
  argument, a key or a shell to arrive, and no command definition is ever
  accepted from the phone; a stolen LAN token can open the apps and press
  the chords the PC's owner chose, and cannot turn into remote code
  execution, a macro player or a keyboard that types. A selection
  names only an opaque id the agent itself just offered in the state, or
  `null` for automatic: the ids are salted hashes (see below), never an app
  id or a path, and anything not in that exact shape is refused before it is
  looked up. The phone can never send a shell command, a file path, an app id, a
  host to ping, or arguments — there is no endpoint that accepts them. Shortcuts are resolved from this PC's own registry, install folders
  and package list. Sleep and display-off are in the catalogue; shutdown
  and restart deliberately are not, anywhere in the agent.
- **The agent pings 1.1.1.1.** One ICMP echo to that fixed address, no more
  often than every 10 seconds with a 2-second timeout, in the background,
  so the panel can show whether the internet is reachable. Nothing else is
  sent anywhere, the address cannot be changed by the phone, and if ICMP
  is blocked or the PC is offline the panel simply shows no ping.
- Request bodies are capped at 16 KB and validated at the boundary; a
  panel config body alone may be 256 KiB, counted as it is read — sized
  for three physically full pages of maximum, JSON-escaped text, synced
  beside pending, and no more: the worst valid synced-plus-pending
  document, agent-escaped, is 198,789 bytes (a 99,392-byte upload)
  against the 262,144-byte cap. Duplicate and cross-page tiles pass the
  same strict rules; placement freedom adds no field or endpoint. The synced
  document is checked strictly whole: unknown or duplicate fields refused
  at every level, exact types (no string cells, fractions or numeric
  booleans), the phone's enum names and bounds, fixed catalogue actions
  only, opaque 32-hex app, command and logo ids, bounded text, tiles inside
  the grid and their kind's limits with no overlap, and no field a chord,
  path or URL could arrive in. Identity is the authenticated token's device, never
  an id in a body, so one paired phone cannot read or write another's panel.
  A config can name a PC app only by an id this PC issued, which grants
  nothing the tile did not already have.

## Protocol (v1)

Base: `http://<pc-address>:8767`. JSON, camelCase. Errors are
`{"error": "..."}`, except a refused media control, seek or selection,
which is that response itself with `ok: false`. Everything except health
and pair needs
`Authorization: Bearer <token>`. The health name remains
`rayed-deck-agent` because it is protocol v1's identifier, not the product
name.

| Method | Path | Notes |
| --- | --- | --- |
| GET | `/api/v1/health` | No auth. `{"name":"rayed-deck-agent","version":"0.6.1","hostName":"PC","pairingAvailable":true}`; `pairingAvailable` is false while pairing is locked or the code has expired |
| POST | `/api/v1/pair` | `{"code":"123456","deviceName":"Android"}` → `{"token":"...","hostName":"PC"}`; 400 bad shape, 401 wrong or expired code, 429 pairing temporarily locked (the error says roughly how many seconds remain, and nothing about the code) |
| GET | `/api/v1/state` | Full snapshot, see below |
| GET | `/api/v1/media/artwork/{id}` | The selected track's artwork bytes (`image/png`, `image/jpeg` or `image/webp`, sniffed from the bytes); 404 JSON unless `id` is exactly the `artworkId` the state just named |
| POST | `/api/v1/actions/{id}` | `{"ok":true,"message":"..."}`; 404 unknown id, 409 app not installed / no audio device / sleep not available or refused. The three media controls go to the selected media session, and a refusal there is 409 `{"ok":false,"message":"..."}` (see below) |
| POST | `/api/v1/media/seek` | `{"positionMs":65000}` → `{"ok":true,"message":"..."}`; 400 missing, negative or non-numeric position (a string or fraction is not coerced), 409 `{"ok":false,"message":"..."}` when nothing is playing, the selected app reports no timeline, or it will not be seeked. The position is clamped to the track |
| POST | `/api/v1/media/select` | `{"id":"<opaque id from the state>"}` pins that session, `{"id":null}` returns to automatic → `{"ok":true,"message":"..."}`; 400 any other shape, type or id format (an extra field, a number, an app id), 409 `{"ok":false,"message":"..."}` when the id names no living session |
| GET | `/api/v1/custom-apps` | `{"apps":[{"id":"<32 lowercase hex>","label":"OBS"}]}` — the programs chosen at the PC, in the order they were added, ids and labels only, never a path; an empty list when none were chosen |
| GET | `/api/v1/custom-apps/{id}/icon` | The program's own icon as `image/png`, transparency kept, at most 256 pixels and 256 KiB, `Cache-Control: private, no-cache`; 400 an id that is not 32 lowercase hex, 404 a well-shaped id nobody registered or that was removed, a program that is gone, or a program with no icon of its own — never Windows' generic program picture |
| POST | `/api/v1/custom-apps/{id}/launch` | No body is read. `{"ok":true,"message":"OBS opened."}`; 400 an id that is not 32 lowercase hex, 404 a well-shaped id nobody registered or that was removed, 409 `{"error":"..."}` when the program is gone, needs administrator rights, or will not start |
| GET | `/api/v1/commands` | `{"commands":[{"id":"<32 lowercase hex>","label":"Region screenshot","kind":"builtin","detail":"Win+Shift+S","icon":"CAMERA"}]}` — the built-in Windows shortcuts, then the hotkeys made at the PC (`"kind":"hotkey"`, at most 24); ids, labels, words and icon names only, never a key code |
| POST | `/api/v1/commands/{id}/run` | No body is read. `{"ok":true,"message":"Win+Shift+S shortcut sent."}` — sent, never an outcome faked; 400 an id that is not 32 lowercase hex, 404 a well-shaped id nobody issued or a removed hotkey, 409 when Windows refuses the input (an administrator program in front, usually) |
| POST | `/api/v1/volume` | `{"level":64}` (whole number 0–100) → `{"ok":true,"level":64}` |
| GET | `/api/v1/panel-config` | The caller's panel: `{"revision":0,"pendingRevision":null,"config":null,"pendingConfig":null}` before a first sync, then the current document and any queued PC edit. The device is the token's, never named in a request |
| PUT | `/api/v1/panel-config` | `{"baseRevision":1,"config":{...}}` → `{"revision":2}`. The base must be the current revision (0 for a first sync) with no PC edit pending; 409 `{"revision":...,"pendingRevision":...}` otherwise, 400 for any document outside the strict rules, 413 past 256 KiB |
| POST | `/api/v1/panel-config/ack` | `{"revision":2}` applies the queued PC edit → `{"revision":2}`; the revision already current is the same success again, anything else 409 |
| POST | `/api/v1/unpair` | Revokes the caller's token and drops its panel config → `{"ok":true}` |

The custom-app endpoints are additions, and the state response is
unchanged by them: an older phone never asks and keeps working exactly as
before, and an older agent 404s the route itself, which is how a newer
phone knows there are no PC app tiles to offer. The icon endpoint is a
later addition of the same kind: an older agent 404s the route itself,
which a newer phone reads as "no logo" and falls back from, and an older
phone never asks. All of them need the bearer token like everything else;
an unpaired phone gets the plain 401, before any id is even looked at. The
panel-config endpoints are additions of the same kind: an older phone never
asks, an older agent 404s the route, and the state response is unchanged.
A config document is `{"version":1,"name":...,"layout":{"version":1,
"pages":{"system":[...],"home":[...],"controls":[...]}},"settings":{...}}`
— the phone's layout JSON with optional tile `titleOverride`,
`subtitleOverride`, `shortcutLabels` (parallel to `shortcutIds`, blank
meaning default) and the `COMMAND` kind (`commandId`, `commandLabel`,
optional `commandDetail`, `icon` and `logoId`, nothing else; no other kind
may carry command fields), and its settings by their enum names, `customAccent`
`"#RRGGBB"` or `null` included. Unknown fields are refused rather than
ignored, so a newer phone learns at once that this agent is older than its
document instead of a round trip quietly dropping a field; optional tile
fields may be absent or `null`. Update both sides to v0.6.1 together:
an older agent 400s a duplicate or cross-page upload (or one past its
old 64 KiB cap) whole, the phone keeping its local layout untouched and
re-offering only on change or restart, though a pending old PC editor
save could supersede phone duplicates, so none should be left pending;
this agent queues a duplicate edit whole, and an older phone will not
apply or acknowledge it, so the status stays queued. Nothing is
silently dropped or trimmed in either direction.

`GET /api/v1/state` returns `hostName`, `uptimeSeconds`, `cpuPercent`,
`cpuHistory` (last ~60 one-second samples), `memory`
(`totalBytes`/`usedBytes`), `network` (`downBytesPerSecond`,
`upBytesPerSecond`, `historyDownBytesPerSecond`, `pingMs`), `disks`
(`name`/`label`/`totalBytes`/`freeBytes`; **every** fixed drive that is
ready, uncapped — how many to show is the phone's business), `processes`
(top 6 apps by CPU, then memory; processes with the same name are grouped
into one row before ranking), `volume`
(`available`/`level`/`muted`/`deviceName`), `media`
(`available`/`title`/`artist`/`isPlaying`/`artworkId`/`positionMs`/
`durationMs`/`canSeek`; the selected media session, in the shape the field
has always had, with title and artist `null` when nothing is playing),
`actions` (`id`/`available`, the whole catalogue below in that order),
`processRankings` (`cpu`/`ram`, see below), and `mediaSessions` (see below).

`artworkId` is the lowercase hex SHA-256 of the current thumbnail's exact
bytes, or `null` when there is no usable artwork — none supplied, an
unsupported or corrupt image, or anything over 2 MiB. Only PNG, JPEG and
WebP are served, identified by magic bytes rather than a claimed content
type. Older phones ignore the field. Authenticated requests may also carry
an `X-Deck-Device-Name` header (the phone's model, printable ASCII); the
agent cleans it and uses it for the window's device list, and a blank or
generic value never overwrites a known name. An invalid or revoked token is
still a plain 401 everywhere.

`pingMs` is the last ICMP round trip to 1.1.1.1 (see Security limits), or
`null` when there is no fresh answer: not measured yet, offline, ICMP
blocked, or a result more than 30 seconds old. A failed measurement clears
the previous number at once rather than leaving a healthy-looking one on
screen, and the measurement runs on its own loop, so it can never slow a
state poll. `deviceName` is the default output device's friendly name from
the same device the volume came from, cleaned of control and format
characters and capped at 64 characters, or `null` when Windows will not
name it; a missing name never costs the volume.

`positionMs`/`durationMs` are the selected app's own timeline, or `null`
when it reports no valid one (a live stream, zeros, an end at or before
the start); a duration is only ever sent positive, and the position is
clamped inside it. Many apps update the timeline only on a change, so a
playing position is carried forward by the time since the app's update
stamp when that stamp is sane (not default, not in the future beyond a
few seconds of clock skew, not more than a day old); paused is the
reported position exactly. `canSeek` is true only when there is a valid
timeline **and** the app says its playback position can be changed.
Seeking reads the sessions fresh and aims at the selected one, clamps the
request to `[0, duration]`,
gives the app two seconds to answer, and drops the media cache on success
so the next poll shows where the track really landed.

`mediaSessions` is every usable Windows media session and which one
`media` is, from the same reading, so the card and the switcher can never
name different sessions: `{"mode":"auto"|"pinned","selectedId":...,
"sessions":[{"id":...,"appName":...,"title":...,"artist":...,
"isPlaying":...}]}`. Sessions keep the order Windows enumerated them in,
and a session naming neither a title nor an artist is left out rather than
shown with invented text. The field is `null` only when the media session
API is unavailable; a PC with nothing playing sends the object with no
sessions, automatic and no selection, so the two can be told apart. An
older agent omits it altogether and an older phone ignores it and keeps
reading `media` alone.

Windows' own current session used to be the whole story, and with several
things playing it shows the latest and hands the card back to the first
when that one is paused. Selection is therefore the agent's own, one for
the whole agent and in memory only — one PC, one panel, and the media and
artwork caches are already shared the same way, so a second phone sees and
steers the same card; a restart is automatic again. **Automatic** prefers
Windows' current session while it is playing, then any playing session in
enumeration order, but when nothing is playing it stays on the session
last shown for as long as that session exists, falling back to Windows'
current and then the first session only when it is gone. So pausing the
thing you were watching never swaps the card while nothing else plays;
if something else is still playing, automatic follows the playing session,
which is what pinning is for. **Pinned**, by `POST /api/v1/media/select`,
stays on the named session playing or paused, whatever else starts, until
it disappears — then automatic takes over from that same reading — or the
phone asks for automatic with `{"id":null}`, which starts from the card as
it stands.

Play/pause, next and previous are asked of the selected session directly
(`TryTogglePlayPauseAsync` and its siblings), as seek, timeline and artwork
already belong to it, each given two seconds to answer. A global media key
is pressed **only** when there is no media session at all, or the API
itself is unavailable, because then there is nothing to aim at and an app
that never registered a session may still answer the key. A session that
exists but names no track, or a selected app that disables the control,
refuses it or never answers, is an honest 409: falling back to the global
key there would hit whichever app Windows fancies and call it a success.

A session `id` is opaque on purpose. Windows gives a media session no
identity of its own — only the app it belongs to and its place in the
enumeration, and an app with several tabs playing has several sessions
under one app id — so identity here is the app id plus the session's
occurrence among that app's sessions, counted over the whole enumeration
including blank sessions, so one gaining its title never renumbers its
neighbours. The track is no part of it, so a song changing never breaks a
pin. What the phone receives is 32 lowercase hex characters of that
identity hashed with a random per-process salt, never the app id itself.
The limits are the ones Windows leaves: enumeration order is assumed
stable between readings, as it is in practice, but if one of two sessions
from the same app closes, the survivor takes the earlier ordinal and so
the earlier id — a pin on the closed one can land on its sibling, and a
pin on the survivor looks like it disappeared and returns to automatic.
Windows' current session likewise has to be recognised among the listed
ones by app, title and artist, with playback breaking a tie; identical
sessions that still cannot be told apart leave the current session unknown
for that poll rather than guessed, and automatic has fallbacks for it.
`appName` is made from the app id safely: the common players (Chrome,
Brave, Edge, Firefox, Spotify, VLC, Windows Media Player, iTunes, Apple
Music, Opera, mpv, foobar2000) recognised by the exact ids they register,
desktop and Store spellings alike, anything else named plainly from its own
id, cleaned of control and format characters, capped at 40 characters, and
"Media app" when the id names nothing readable, so a row is never blank.

`processRankings` carries the top 6 apps twice: `cpu`, which is exactly
the `processes` list older phones already read, and `ram`, the top 6 by
summed memory (then CPU, then name, so the order is never left to chance).
Both come from one sample taken every two seconds, grouped by app name
before either list is cut, so a quiet app holding a lot of memory can top
`ram` without ever appearing in `cpu`, and an app in both shows identical
numbers. The field is `null` only until the first process sample exists;
an older agent omits it altogether and an older phone ignores it. There is
no network or GPU list: Windows does not hand an ordinary, non-admin
program trustworthy per-process network bytes (see Known limits), and
there is no GPU monitor yet. If either becomes real later it will be added
as a new nullable list beside `cpu` and `ram`, not squeezed into them.

Media state is cached for only 250 ms, long enough to fold a burst of
polls into one reading and well under the phone's roughly one-second poll,
so an ordinary poll reads the Windows media sessions fresh. After a
successful media control (`media-previous`, `media-play-pause`,
`media-next`), seek or change of selection, the snapshot is dropped and readings that begin in the next
second are answered but not stored, because the playing app may take a
moment to report that it paused or changed track and caching that first,
still-stale reading would keep serving it. A reading already under way
when the action lands can never be stored afterwards either. The artwork
keeps its own cache keyed by session and track identity, so none of this re-reads a
thumbnail on pause. Volume and mute were never cached at all: every state
poll reads the default output device through Core Audio again.

Fixed action ids, in `/state` order: `chrome`, `brave`, `edge`, `vscode`,
`files`, `premiere`, `photoshop`, `notepad`, `calculator`, `task-manager`,
`settings`, `mute-volume` (toggles mute), `lock-pc`, `sleep-pc`,
`display-off`, `media-previous`, `media-play-pause`, `media-next`.
WhatsApp is deliberately excluded: it is a Store app whose presence cannot
be detected reliably enough to report honestly.

Availability is what was found on this PC; installs are re-checked every
minute. Chrome, Brave and VS Code come from their registered App Path,
then the usual install folders, per-user included. Edge is the stable
install folders only, with no App Path: every channel's executable is
called `msedge.exe`, so a registered path could be Beta or Dev passed off
as Edge. Premiere and Photoshop come from their App Path, then the newest
year-stamped Adobe folder that still holds the executable. Files,
Task Manager and Notepad are the system executables if they exist —
Notepad falls back to the per-user app-execution alias, and launching the
system copy follows the user's own alias setting between the Store and
classic Notepad. Calculator is the one Store app: System32's `calc.exe`
stub exists whether or not the app does, so instead the package list is
asked for the exact `Microsoft.WindowsCalculator_8wekyb3d8bbwe` package family installed
for this user as a real app package, and only then is its registered
`ms-calculator:` scheme offered. Settings, mute, lock, display-off and the
media controls are Windows itself and always offered (mute still refuses
with 409 when there is no output device, and a media control may still be
refused by the selected app, as above); sleep is offered only when Windows'
power capabilities say this PC can suspend (S1-S3, or S0 low power idle
for a Modern Standby machine).

`sleep-pc` is `SetSuspendState(false, false, false)`: suspend, never
hibernate, never forced, wake events left enabled. It returns only when
the machine wakes, so **the phone disconnects during sleep and reconnects
on wake** — that is the expected behaviour, not a failure, and a refusal
from Windows is a 409 with the PC still awake. `display-off` broadcasts
`WM_SYSCOMMAND` / `SC_MONITORPOWER` / 2: the screens go off, the PC and
the agent keep running, and **any input at the PC wakes the display**.

Honest-data notes: headline CPU uses
`\Processor Information(_Total)\% Processor Utility`, the frequency-scaled
metric Windows Task Manager shows, capped at 100. Sampling intervals differ,
so it should track Task Manager closely rather than match every second. If
that counter is unavailable, the agent falls back to GetSystemTimes without
mixing the two metrics in one history. Network rates sum every adapter that
is up and not loopback, so a VPN tunnel can count traffic twice, and the
counters are IPv4's. That was looked at again for v0.4 and left alone on
purpose: .NET does not expose which adapter is real hardware, common VPNs
present as Ethernet with a gateway, so filtering by type and gateway would
still double-count them while risking a blank card on tethering or PPPoE.
The correct fix reads the hardware-interface flag from `GetIfTable2` and
needs a real PC with a VPN to verify, so it waits rather than claiming a
fix that is not one. Process CPU
is each process's share of the whole machine, worked out per process and
then summed by app name (case-insensitive, capped at 100) with memory, so
a browser spread over many processes appears once with its real total
instead of repeating down the list. The row shape is unchanged
(`name`/`cpuPercent`/`memoryBytes`). Now playing comes from the
Windows system media sessions; if that API is unavailable, `media.available`
is `false`, `mediaSessions` is `null`, and the global media keys still work. Volume comes from Core Audio and
reports `available: false` when there is no output device.

## Building

Needs the .NET 10 SDK. From a fresh clone, in this `agent/` directory
(the `global.json` here selects the Microsoft Testing Platform test runner):

```sh
dotnet test tests/RayedDeck.Tests -c Release
dotnet publish src/RayedDeck.Agent -p:PublishProfile=win-x64
```

The agent targets `net10.0-windows10.0.19041.0` (Windows 10 2004+; the media
session API needs it) with `EnableWindowsTargeting`, so it also cross-compiles
from Linux/macOS. The interface is code-only WPF: no XAML files, because
markup compilation does not cross-compile, so control templates are parsed
at run time with a code-built fallback. WinForms remains only for the tray
icon and System.Drawing icon extraction, and the single file includes the
native WPF libraries for self-extraction.
No trimming: COM and WinRT interop do not trim safely. The self-contained
single file needs no .NET install on the PC. The publish settings are the
project's, not a remembered command line: the csproj makes any runtime
publish self-contained and single-file, and
`src/RayedDeck.Agent/Properties/PublishProfiles/win-x64.pubxml` names
Release, win-x64 and `agent/publish/`. A plain build has no runtime
identifier and is untouched, so tests, format and CI build as before.

The black, white and blue app icon is generated into `obj/` during the build
by text source under `src/RayedDeck.Agent/build/`; no binary `.ico` is stored
in the repository. Internal project and namespace names retain `RayedDeck` to
avoid gratuitous churn, while the assembly, product, window and executable
are `ol-DeckAgent`.

Layout:

- `src/RayedDeck.Core` — platform-free logic: pairing codes and lockout
  backoff, token hashing and storage (including the pre-v0.3 migration and coalesced last-seen
  writes), validation, the action allowlist, history buffer, CPU math,
  network-address selection, process grouping, artwork sniffing and ids,
  the auto-start command, media timeline arithmetic, media session
  identity, current-session matching, the automatic/pinned selection
  state machine and app display names, the media snapshot cache and its
  action rules, the ping cache and its interval/expiry rules, the custom
  app rules, registry and opaque ids, the PC app icon caps, PNG boundary
  check and stamp-keyed cache, the network-category choice, the
  bounded redacted log and the diagnostics report, the panel layout and
  its editor engine mirrored from the phone, the strict synced-config
  codec and revision store, the command catalogue, hotkey rules and store,
  the editor's sections, deferred rebuilds and window sizing rules, wire DTOs.
- `src/RayedDeck.Agent` — the Windows half: WPF windows and tray icon,
  single-instance claim, per-user Run-key auto-start, Kestrel minimal APIs
  (no admin URL ACL needed), PDH/P/Invoke stats, the background ping,
  Core Audio volume and device name, WinRT media sessions and their
  targeted controls, thumbnail and seek, shortcut and package resolution,
  the program picker, direct custom-app launch and icon extraction from
  the registered executable, the Network List
  Manager category reading, the `--quit` request, sleep and display power,
  the layout editor window and its phone canvas, the shared WPF theme,
  templates and dialogs, SendInput for one command chord, build-time icon
  generation.
- `tests/RayedDeck.Tests` — xUnit tests for the core; they run on any OS.

## Known limits in v0.6.1

- Command tiles send a chord and cannot see what it did: Game Bar may be
  disabled, a desktop with nothing recordable records nothing, clipboard
  history and the emoji panel follow Windows' own settings, a custom chord
  reaches whatever program is in front (and an administrator program or the
  lock screen refuses it), and a game that reads the keyboard below
  Windows' input may ignore an injected chord altogether. There is no
  key capture in the hotkey dialog — modifiers are toggles and the key is a
  list — no numpad or media keys, and no search in the tile library; the
  sections are short enough without one.
- The layout editor needs a phone that has synced once, edits one phone at
  a time, and queues rather than pushes: the phone applies an edit when it
  next syncs, so a phone that never connects keeps its old panel. Its
  preview is shapes, words and colours, not live values or the phone's
  exact card interiors, and a phone-picked logo shows as a placeholder
  because the picture stays on the phone; new logos are picked there.
  There is no dragging a tile directly between pages - any kind can be
  added on any page instead - at most 18 tiles fit a page, a long note
  is bounded with an ellipsis or clip in the preview and clips at a
  small phone tile's edge, and a duplicate edit queued for an older
  phone stays queued until that phone updates.

- No Windows service: the agent runs in the signed-in user's session, in the
  window or the tray, and auto-start begins at sign-in rather than at boot.
- Artwork is whatever thumbnail the playing app gives Windows; some apps
  supply none, or a small one, and the panel shows no picture rather than a
  made-up one. The timeline is the same bargain: an app that reports none,
  or will not be seeked, gets no progress bar and a refused seek rather
  than a guessed position, and an app that updates its timeline rarely
  can still drift between updates.
- Media sessions have no identity in Windows beyond their app and their
  place in the enumeration, so two sessions from one app are told apart by
  occurrence alone: one closing renumbers the survivor, with the pin
  consequences spelled out above, and identical sessions can leave
  Windows' current one unrecognised for a poll. A session naming no track
  is not listed or controllable, and an app that disables a control — a
  play/pause toggle included — is refused rather than reached with a
  global key that might land on another app. The selection is one per
  agent, in memory: a restart is automatic again.
- Ping needs ICMP to 1.1.1.1 to get through; a router, firewall or
  provider that drops it means no ping number, which says nothing about
  whether the internet itself works.
- Sleep disconnects the phone until the PC wakes, and nothing here can
  wake it (no Wake-on-LAN). Display-off lasts until the next input at the
  PC, and some apps or drivers turn the screens straight back on.
- No per-app network ranking, and no GPU ranking or monitor. This is a
  Windows permission limit, not an oversight: the kernel tracing session
  that can attribute packets to processes cannot be started by an
  ordinary user token (it needs elevation, or a tracing group an admin
  has set up beforehand), and turning on per-connection TCP byte counters
  likewise requires an elevated administrator, while covering TCP only —
  UDP and QUIC traffic, much of a browser's, would be invisible, as would
  short-lived connections. The connection tables an ordinary program may
  read name endpoints and owning processes but carry no byte counts, a
  process's total I/O bytes mix disk, pipes and devices in with any socket
  traffic, and the system's app-usage database is protected, undocumented
  and written far too rarely to be a live rate. Rather than relabel
  connection counts or disk I/O as network use, or demand admin rights for
  a desk panel, the agent sends no network field at all; the whole-PC
  download/upload rates remain real adapter counters.
- PC app tiles open ordinary program files only: no Store apps, scripts,
  shortcuts or arguments, administrator-only programs are refused, and a
  game may still insist on its launcher or anti-cheat (see PC apps above).
  A tile's logo is only as sharp as the icon the program ships: one whose
  best is 32 or 48 pixels is resampled up by Windows and soft on a big
  tile, one with no icon resource gets the phone's fallback rather than a
  generic picture, and the first icon resource is the one shown, as in
  Explorer, even where a program carries several. Network rates can still double-count a VPN tunnel and
  miss IPv6, for the reason given in the honest-data notes. The
  Public-network warning is only as good as the adapter choice above it: a
  VPN with its own gateway can still be the address shown on some machines.
- HTTP, not HTTPS (see Security limits).
- No discovery/mDNS: the address is typed in once. If the router gives the PC
  a new address, pair again with the new one (a DHCP reservation avoids this).
- One port, fixed: 8767.
