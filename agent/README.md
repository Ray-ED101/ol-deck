# ol-DeckAgent — Windows agent (v0.3.4)

A small windowed program that runs on the Windows 10/11 PC and serves the
ol. deck Android panel over the home network: live CPU / memory / network /
disk / process stats, volume and media controls (every media session, a
pinned or automatic selection, track position and seek included), and a fixed set of app and PC controls. Original code, written
for this project.

## Running it

Run `ol-DeckAgent.exe` on the PC. No install, no admin rights. Its window
shows:

- the PC name and version,
- the primary **IP address** and **port** as separately labelled values,
  with other local addresses smaller and labelled by adapter,
- a large 6-digit pairing code and its countdown — or, instead of a code,
  that it has expired or that pairing is locked and for how much longer,
- every paired device by name, whether it is connected now or when it was
  last seen, when it paired, and a **Remove** button for each,
- a **Start with Windows** toggle,
- **New code (Ctrl+R)**, **Hide to tray** and **Quit agent** buttons.

The adapter with a default gateway is shown first. A VPN with its own
gateway can still be selected on some machines, which is why the other
labelled addresses remain visible.

On the phone, join the same home network (the PC may be on Ethernet), open
ol. deck, and enter the IP address, port and code. If Windows Firewall asks,
allow **Private** networks only, and make sure the PC's active Ethernet or
Wi-Fi connection is itself set to Private, not Public — a Public profile
blocks the phone even when the agent is allowed on Private networks.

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

## Security limits — read this

- **Home network only. Never port-forward port 8767** or expose the agent to
  the internet. v0.3.4 uses plain HTTP on the LAN for reliability, so traffic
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
- The phone can only trigger the fixed action ids listed below, plus a
  volume level, a seek position and a media-session selection. A selection
  names only an opaque id the agent itself just offered in the state, or
  `null` for automatic: the ids are salted hashes (see below), never an app
  id or a path, and anything not in that exact shape is refused before it is
  looked up. The phone can never send a command, a file path, an app id, a
  host to ping, or arguments — there is no endpoint that accepts them. Shortcuts are resolved from this PC's own registry, install folders
  and package list. Sleep and display-off are in the catalogue; shutdown
  and restart deliberately are not, anywhere in the agent.
- **The agent pings 1.1.1.1.** One ICMP echo to that fixed address, no more
  often than every 10 seconds with a 2-second timeout, in the background,
  so the panel can show whether the internet is reachable. Nothing else is
  sent anywhere, the address cannot be changed by the phone, and if ICMP
  is blocked or the PC is offline the panel simply shows no ping.
- Request bodies are capped at 16 KB and validated at the boundary.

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
| GET | `/api/v1/health` | No auth. `{"name":"rayed-deck-agent","version":"0.3.4","hostName":"PC","pairingAvailable":true}`; `pairingAvailable` is false while pairing is locked or the code has expired |
| POST | `/api/v1/pair` | `{"code":"123456","deviceName":"Android"}` → `{"token":"...","hostName":"PC"}`; 400 bad shape, 401 wrong or expired code, 429 pairing temporarily locked (the error says roughly how many seconds remain, and nothing about the code) |
| GET | `/api/v1/state` | Full snapshot, see below |
| GET | `/api/v1/media/artwork/{id}` | The selected track's artwork bytes (`image/png`, `image/jpeg` or `image/webp`, sniffed from the bytes); 404 JSON unless `id` is exactly the `artworkId` the state just named |
| POST | `/api/v1/actions/{id}` | `{"ok":true,"message":"..."}`; 404 unknown id, 409 app not installed / no audio device / sleep not available or refused. The three media controls go to the selected media session, and a refusal there is 409 `{"ok":false,"message":"..."}` (see below) |
| POST | `/api/v1/media/seek` | `{"positionMs":65000}` → `{"ok":true,"message":"..."}`; 400 missing, negative or non-numeric position (a string or fraction is not coerced), 409 `{"ok":false,"message":"..."}` when nothing is playing, the selected app reports no timeline, or it will not be seeked. The position is clamped to the track |
| POST | `/api/v1/media/select` | `{"id":"<opaque id from the state>"}` pins that session, `{"id":null}` returns to automatic → `{"ok":true,"message":"..."}`; 400 any other shape, type or id format (an extra field, a number, an app id), 409 `{"ok":false,"message":"..."}` when the id names no living session |
| POST | `/api/v1/volume` | `{"level":64}` (whole number 0–100) → `{"ok":true,"level":64}` |
| POST | `/api/v1/unpair` | Revokes the caller's token → `{"ok":true}` |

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
is up and not loopback, so a VPN tunnel can count traffic twice. Process CPU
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
dotnet publish src/RayedDeck.Agent -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -o publish
```

The agent targets `net10.0-windows10.0.19041.0` (Windows 10 2004+; the media
session API needs it) with `EnableWindowsTargeting`, so it also cross-compiles
from Linux/macOS. The interface is code-only WinForms, chosen because it
builds cleanly cross-platform alongside ASP.NET Core and the WinRT media API.
No trimming: COM and WinRT interop do not trim safely. The self-contained
single file needs no .NET install on the PC.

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
  action rules, the ping cache and its interval/expiry rules, wire DTOs.
- `src/RayedDeck.Agent` — the Windows half: WinForms window and tray icon,
  single-instance claim, per-user Run-key auto-start, Kestrel minimal APIs
  (no admin URL ACL needed), PDH/P/Invoke stats, the background ping,
  Core Audio volume and device name, WinRT media sessions and their
  targeted controls, thumbnail and seek, shortcut and package resolution,
  sleep and display power,
  build-time icon generation.
- `tests/RayedDeck.Tests` — xUnit tests for the core; they run on any OS.

## Known limits in v0.3.4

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
- HTTP, not HTTPS (see Security limits).
- No discovery/mDNS: the address is typed in once. If the router gives the PC
  a new address, pair again with the new one (a DHCP reservation avoids this).
- One port, fixed: 8767.
