# ol-DeckAgent — Windows agent (v0.2.1)

A small windowed program that runs on the Windows 10/11 PC and serves the
ol. deck Android panel over the home network: live CPU / memory / network /
disk / process stats, volume and media controls, and a fixed set of app
shortcuts. Original code, written for this project.

## Running it

Run `ol-DeckAgent.exe` on the PC. No install, no admin rights. Its window
shows:

- the PC name and version,
- the primary **IP address** and **port** as separately labelled values,
  with other local addresses smaller and labelled by adapter,
- a large 6-digit pairing code, its countdown, and whether it has expired,
- paired-device count and whether a paired phone has contacted the agent,
- **New code (Ctrl+R)** and **Stop agent** buttons.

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
expired and someone at the PC must generate a new one. Closing the window or
clicking **Stop agent** stops the server. If port 8767 is already in use, or
startup otherwise fails, the agent shows a visible error message.

## Security limits — read this

- **Home network only. Never port-forward port 8767** or expose the agent to
  the internet. v0.2.1 uses plain HTTP on the LAN for reliability, so traffic
  (including the pairing code and token) is not encrypted; anyone already on
  your Wi-Fi could in principle observe it. That is the accepted trade-off
  for a home desk panel, not a design for untrusted networks.
- Pairing needs the 6-digit code shown on the PC screen. Codes are
  cryptographically random, expire after 10 minutes, work once, and rotate
  after 5 wrong attempts. Attempts against an expired code do not mint a
  replacement.
- After pairing, the phone holds a 32-random-byte token. The PC stores only
  its SHA-256 hash (in `%LOCALAPPDATA%\RayedDeck\paired-devices.json`), so the
  file on disk cannot be replayed. The folder keeps its v0.1 name so the
  rename does not discard existing agent pairings. Unpairing from the phone
  revokes its token; deleting that file unpairs everything.
- The phone can only trigger the fixed action ids listed below. It can never
  send a command, a file path, or arguments — there is no endpoint that
  accepts them. Shortcuts are resolved from this PC's own registry and
  install folders.
- Request bodies are capped at 16 KB and validated at the boundary.

## Protocol (v1)

Base: `http://<pc-address>:8767`. JSON, camelCase. Errors are
`{"error": "..."}`. Everything except health and pair needs
`Authorization: Bearer <token>`. The health name remains
`rayed-deck-agent` because it is protocol v1's identifier, not the product
name.

| Method | Path | Notes |
| --- | --- | --- |
| GET | `/api/v1/health` | No auth. `{"name":"rayed-deck-agent","version":"0.2.1","hostName":"PC","pairingAvailable":true}` |
| POST | `/api/v1/pair` | `{"code":"123456","deviceName":"Android"}` → `{"token":"...","hostName":"PC"}`; 400 bad shape, 401 wrong or expired code, 429 too many wrong codes (code rotated) |
| GET | `/api/v1/state` | Full snapshot, see below |
| POST | `/api/v1/actions/{id}` | `{"ok":true,"message":"..."}`; 404 unknown id, 409 app not installed / no audio device |
| POST | `/api/v1/volume` | `{"level":64}` (whole number 0–100) → `{"ok":true,"level":64}` |
| POST | `/api/v1/unpair` | Revokes the caller's token → `{"ok":true}` |

`GET /api/v1/state` returns `hostName`, `uptimeSeconds`, `cpuPercent`,
`cpuHistory` (last ~60 one-second samples), `memory`
(`totalBytes`/`usedBytes`), `network` (`downBytesPerSecond`,
`upBytesPerSecond`, `historyDownBytesPerSecond`), `disks`
(`name`/`label`/`totalBytes`/`freeBytes`, fixed drives), `processes` (top 6
apps by CPU, then memory; processes with the same name are grouped into
one row before ranking), `volume` (`available`/`level`/`muted`), `media`
(`available`/`title`/`artist`/`isPlaying`; title and artist are `null` when
nothing is playing), and `actions` (`id`/`available`).

Fixed action ids: `chrome`, `vscode`, `files`, `premiere`, `lock-pc`,
`task-manager`, `settings`, `mute-volume` (toggles mute), `media-previous`,
`media-play-pause`, `media-next`.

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
Windows system media session; if that API is unavailable, `media.available`
is `false` and the media keys still work. Volume comes from Core Audio and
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

- `src/RayedDeck.Core` — platform-free logic: pairing codes, token hashing
  and storage, validation, the action allowlist, history buffer, CPU math,
  network-address selection, process grouping, wire DTOs.
- `src/RayedDeck.Agent` — the Windows half: WinForms window, Kestrel minimal
  APIs (no admin URL ACL needed), PDH/P/Invoke stats, Core Audio volume,
  WinRT media session, shortcut resolution, build-time icon generation.
- `tests/RayedDeck.Tests` — xUnit tests for the core; they run on any OS.

## Known limits in v0.2.1

- The agent window must stay open; no tray icon, service, or auto-start yet.
- HTTP, not HTTPS (see Security limits).
- No discovery/mDNS: the address is typed in once. If the router gives the PC
  a new address, pair again with the new one (a DHCP reservation avoids this).
- One port, fixed: 8767.
