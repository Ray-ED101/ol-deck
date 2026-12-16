# ol-deck — setup (v0.7.8-beta)

ol-deck turns a spare Android phone into a landscape desk panel for a
Windows 10/11 x64 PC, over your home Wi-Fi/LAN. This is a beta: wider
real-device testing is still needed.

You need:

- An Android phone, API 26 or newer, ideally on a stand and plugged in
- A Windows 10/11 x64 PC on the same home network (the PC can be on
  Ethernet while the phone is on Wi-Fi)
- From the v0.7.8-beta release: `ol-deck-v0.7.8.apk` and the agent zip

Read the security section at the end once before running this.

## 1. Run the agent on the PC

1. If an older agent is running, quit it first (tray icon → **Quit**).
2. Extract the agent zip to a **fresh folder** — not over an old copy.
   Each agent is a self-contained folder, not a single executable, so
   keep the whole folder together; the executable needs the files beside
   it.
3. Run one agent, not both:
   - **`normal\ol-DeckAgent.exe`** — the recommended default. The full
     agent, with no admin rights.
   - **`admin\ol-DeckAgent-Admin.exe`** — the same full agent, same
     pairing, configuration, port and version, but elevated, with a UAC
     prompt at launch. Use it only if you need elevated tasks, such as
     closing Task Manager or other elevated apps, protected process data
     where Windows allows it, or the Location device switch. Running
     elevated is riskier. Ordinary apps it launches are de-elevated, with
     Task Manager as the narrow exception.
4. If Windows Firewall asks, allow **Private** networks only. Leave
   Public unticked, and make sure the PC's active connection is itself
   set to Private, or Windows Firewall will block the phone.
5. The agent window shows the PC's IP address, port (8767) and a 6-digit
   pairing code. The code is short-lived (10 minutes) and works once;
   generate a new one at the PC if it expires.

The agent lives in the system tray; closing the window does not stop the
panel. Use tray **Quit** to stop it. Optional auto-start is off by
default, and belongs to the normal agent — Windows does not start an
administrator program from the sign-in Run key.

Windows SmartScreen may warn because the agent is unsigned. Only run a
copy you downloaded from this project or built yourself, and check it
against the release checksums.

## 2. Install the phone app

1. Copy `ol-deck-v0.7.8.apk` to the phone and open it.
2. Allow installing from that app if Android asks. The APK is
   debug-signed, so install warnings are expected.
3. Open ol-deck. The panel is landscape and meant to stay on, so keep the
   phone plugged in. Do not use a phone with a swollen battery as an
   always-on panel.

## 3. Pair

Enter the IP address shown by the agent, leave or change the port (8767),
enter the 6-digit code, and tap **Pair**. After pairing the phone holds a
random token and the PC stores only its hash. Repeated wrong codes lock
pairing out for a while; a new code generated at the PC clears it,
because you are physically there.

There is no device discovery or QR pairing yet, so the address is typed
once. If your router later gives the PC a different address, pair again
with the new one — a DHCP reservation for the PC prevents this.

## 4. Make it yours

The layout editor is available on both the phone and the PC: drag and
drop tiles on a 48×24 grid, resize them, swap them (including one large
tile with a cluster of small ones when the geometry allows), put any tile
on any page with duplicates, add, rename and delete pages (minimum one),
and turn page cycling on or off. The tile element editor moves and
resizes the elements inside a tile, with absolute decimal-cell sizes.
Custom icons, themes, colours from a colour wheel, and editable titles —
including CPU/GPU names, where blank means automatic — are all part of
the editor.

PC apps and hotkeys are chosen on the PC, never sent from the phone. In
the PC editor, tile previews are rendered by the phone itself, so they
match the real panel. Configuration is synced per device with conflict
handling.

## Updating

Update both sides together: quit the old agent, extract the new agent to
a fresh folder and run it **before, or at the same time as,** installing
the new APK. Mixed versions may refuse layouts or features they do not
understand rather than silently dropping anything.

## Optional: CPU temperature

CPU temperature is shown only if LibreHardwareMonitor or
OpenHardwareMonitor is already running on the PC. Current
LibreHardwareMonitor releases are read through its loopback Remote Web
Server on port 8085 (in LibreHardwareMonitor: Options → Remote Web
Server → Run). It is read locally only — **do not port-forward port
8085**. GPU temperature is NVIDIA NVML only. Without a real sensor
source, no temperature is shown rather than a guessed one.

## Troubleshooting

- **Can't reach the PC:** check the agent is running (window or tray),
  both devices are on the same home network (not mobile data or a guest
  network), and the IP address and port match the agent window. The PC's
  connection must be Private, not Public, and the agent allowed on
  Private networks in Windows Firewall.
- **Port already in use:** another program, or an agent in another
  Windows session, holds port 8767. Quit that copy or free the port.
  Remember the normal and Admin agents share the port — run either, not
  both.
- **Wrong or expired code:** generate a new code at the PC and use the
  newest one. After repeated wrong attempts pairing locks out for a
  while.
- **It worked, then the address changed:** the router gave the PC a new
  address. Pair again with the address the agent now shows, and consider
  a DHCP reservation.
- **An app tile will not close an elevated app:** the normal agent has no
  admin rights, by design. Elevated tasks such as closing Task Manager
  need the Admin agent. Apps are closed gracefully, never force-killed,
  so an app may still ask about unsaved work.
- **The recording tile does not highlight:** known issue in
  v0.7.8-beta. The screen-recording tile may not highlight while Game
  Bar records — confirmed still not lighting on the developer's PC.
  Recording itself starts and stops; detection is evidence-based and
  never faked, and this is to be looked into later.
- **No CPU temperature:** see the optional section above. Administrator
  rights alone are not a sensor.
- **No GPU temperature:** NVIDIA NVML only.
- **No artwork, progress bar or seek:** the playing app does not report
  them to Windows. Titles and media controls still work where supported.
- **Network tile unavailable:** deliberate, for Ethernet safety.
- **No room in the editor:** shrink or remove a neighbour first, then add
  or grow. The editor refuses swaps and sizes that do not fit instead of
  secretly rearranging your panel.

## Security — read this once

ol-deck is for one trusted home network. Traffic is plain HTTP on LAN
port 8767, so the pairing code and token are not encrypted. **Never
port-forward port 8767, never expose the agent to the internet, and never
pair on untrusted Wi-Fi.** Allow Private networks only in Windows
Firewall.

The phone can never send arbitrary commands, paths, arguments or shell
input — only fixed actions and agent-issued opaque IDs, with PC apps and
hotkeys chosen on the PC. That limit holds in both agents, but the Admin
agent is an elevated, network-facing program, which is riskier; the
normal agent is the recommended default. Full detail:
[SECURITY.md](SECURITY.md).
