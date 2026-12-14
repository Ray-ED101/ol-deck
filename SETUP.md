# ol. deck v0.3.4 — setup

Two files: `ol-DeckAgent.exe` for the Windows PC and `ol-deck-v0.3.4.apk`
for the spare Android phone. Both devices must be on the same home network
(the PC can be on Ethernet while the phone is on Wi-Fi).

> **Upgrading:** v0.3.4 installs over v0.2 through v0.3.3 in place,
> keeping your first name and pairing. It is signed with a different debug
> key from the supplied v0.1 APK, though, so Android will not install it
> over v0.1: uninstall the old phone app first, install v0.3.4, enter your
> first name, and pair again. On the PC, quit the old agent first (v0.2.1:
> **Stop agent** or close its window; v0.3 and later: **Quit agent**,
> because closing the window only hides it to the tray), then replace
> `ol-DeckAgent.exe`. The paired-device store survives, including older
> entries. v0.3.4 updates both sides: replace the agent too, because
> choosing between media sources needs the v0.3.4 agent. A v0.3.4 phone
> still works with an older agent (the media switch simply never appears),
> and an older phone ignores the new field; RAM process sorting needs the
> v0.3.2 or later agent.

## 1. Run the agent on the PC

1. Double-click `ol-DeckAgent.exe`. No install and no admin rights. Closing
   the window hides it to the system tray and the panel keeps working;
   double-click the tray icon to reopen it, and use **Quit agent** (or tray
   **Quit**) to actually stop it. Launching the exe again just reopens the
   running copy's window.
2. If Windows Firewall asks, allow **Private** networks only. Leave Public
   unticked.
3. The window shows the PC name, its **IP address** and **port** separately,
   any other local addresses labelled by adapter, and a 6-digit pairing
   code. The code is valid for **10 minutes** and works once. Use
   **New code** or press **Ctrl+R** to replace it; generating a new code
   invalidates the old one. An expired code stays expired until you generate
   a new one at the PC.
4. Optional: tick **Start with Windows** in the window or tray menu to start
   the agent hidden in the tray at sign-in. It is off by default, per-user,
   and needs no admin rights. If you move the exe later, the toggle shows
   off again because the old path is stale; tick it again from the new
   location.

The window also lists paired phones: name, connected or last-seen status,
pairing date, and **Remove**. Removing a phone revokes it immediately; that
phone returns to the pairing screen with a message and needs a fresh code
to pair again. Entries from before v0.3 that have not connected since the
update say so honestly, which is how you can spot and remove stale ones.

Windows may show a SmartScreen warning because this personal build is not
code-signed. Only run the copy you received from this project.

## 2. Install the phone app

1. Copy `ol-deck-v0.3.4.apk` to the spare phone and open it.
2. Allow installing from that app if Android asks, then install.
3. Open **ol. deck**. On first run it asks for your first name in portrait
   and then shows the panel as "<name>. deck". The name is stored only on
   the phone. The panel is landscape and keeps the screen on, so put the
   phone on its stand and keep it plugged in. Do not use a phone with a
   swollen battery as an always-on panel.

## 3. Pair

Pairing is in portrait. Enter the IP address shown by ol-DeckAgent in the
IP box, leave or change the separate port box (8767 is filled in), enter the
6-digit code, then tap **Pair**. Home should show the clock, CPU, memory,
network, now playing, shortcuts and volume. Swipe to switch pages — System
first, Home in the middle (where the panel opens), Controls third — with
dots at the bottom showing where you are. The volume slider
applies while you drag it. Memory turns amber at 75% and red at 90%, top
processes are grouped by app and can sort by CPU or RAM in the card
(per-app network usage needs admin rights on Windows, so it is not offered
rather than faked; GPU sorting waits for a GPU monitor), the Mute control
shows whether the PC is
currently muted, and Lock PC asks for confirmation before locking.

When more than one app has media, a small switch with a count appears on
Now Playing. Auto follows what is playing and stays on the last shown source
when everything is paused; picking a source pins it until it closes or you
choose Auto again. The controls, seek bar and artwork always belong to the
source shown.

Now Playing shows the real cover or thumbnail when the playing Windows app
provides one; some apps provide a video thumbnail or none at all, and then
the gradient placeholder stays. When the app reports a timeline, a progress
bar shows elapsed and total time; you can drag it to seek only where the app
allows seeking (a bar without a thumb is display-only). The panel dims after
five untouched minutes by default: the first tap only wakes it and cannot
press anything underneath. Pairing and name entry never dim, and neither
does an open confirmation or settings.

The gear in the header opens settings full-screen in portrait (Save,
Cancel or Back returns to the panel on the same page): edit your first
name, pick an accent colour, theme, card corners and text size, choose
the start page and what the header shows, change idle dimming (off, 1, 5,
10 or 15 minutes, and how dim), set the sustained-load alert level, pick
a 12/24-hour clock with optional seconds and date, choose and order the 4 Home shortcuts and exactly 8 Controls
tiles from the fixed catalogue (Chrome,
Brave, Edge, VS Code, Files, Premiere, Photoshop, Notepad, Calculator, Task
Manager, Settings, Mute, Lock PC, Sleep PC, Display Off), and optionally
enter one public GitHub repo as `owner/repo` to see its latest CI run in the
Clock card. Settings live only on the phone and survive unpairing. The header
also shows the phone's battery, the Network card shows ping, tapping the
speaker icon mutes, and a small banner appears if CPU or memory stays at the chosen
level (90% by default) or more for 30 seconds (tap it away; it returns only after the load clears).

Sleep PC and Display Off ask for confirmation, like Lock PC. During sleep
the phone shows disconnected and reconnects by itself when the PC wakes;
the display wakes with any PC keyboard or mouse input. There is deliberately
no shutdown or restart.

After unpairing, the last IP address and port remain filled in. The pairing
code and token are not kept in the boxes, so a fresh code from the PC is
always required.

## Security — read this once

The deck uses plain HTTP on your home LAN for reliability. Traffic, including
the pairing code and token, is not encrypted, so someone already on your
Wi-Fi could in principle observe it. Use it only on your own home network,
never port-forward port 8767, and never pair on untrusted Wi-Fi. The phone
can only trigger the agent's fixed actions; it can never send commands or
file paths. Media artwork is served only to a paired phone over the same
LAN connection. Remove a phone in the agent window or unpair from the phone
to revoke its token, or delete
`%LOCALAPPDATA%\RayedDeck\paired-devices.json` on the PC to unpair
everything. That folder deliberately keeps its v0.1 name so existing agent
pairings are not discarded by the rename.

Two honest network disclosures. For the ping readout, the agent sends an
ICMP ping to the fixed address 1.1.1.1 at most every ten seconds; nothing
else is sent, and a dash means no answer, not necessarily no internet. If
you set a GitHub repo in settings, the phone asks api.github.com for that
public repo's latest Actions run at most every five minutes, with no token
or account; GitHub sees the phone's network address and the repo name. Leave
the field blank and the phone never contacts GitHub.

## Troubleshooting

- **Can't reach the PC:** check ol-DeckAgent is still running (window or
  tray icon), both devices are on the same home network (not mobile data or a guest network),
  and the IP address and port match the window. The agent puts the adapter
  with a default gateway first and labels the others; if a VPN or virtual
  adapter is still shown first, use the labelled address on the same subnet
  as the phone. The PC's active connection — Ethernet or Wi-Fi — must be set
  to **Private**, not Public, or Windows Firewall blocks the phone even when
  the agent is allowed on Private networks. In PowerShell as Administrator,
  `Get-NetConnectionProfile` shows the current category; fix it with
  `Set-NetConnectionProfile -InterfaceAlias "<name>" -NetworkCategory Private`.
  If you dismissed the firewall prompt, also allow `ol-DeckAgent.exe` on
  Private networks in Windows Defender Firewall settings. To split agent
  problems from network problems, open
  `http://127.0.0.1:8767/api/v1/health` in the PC browser (agent healthy)
  and `http://<pc-address>:8767/api/v1/health` in the phone browser
  (reachable from the phone).
- **Port already in use:** a second copy of the agent just reopens the
  running one, so this means another program (or an agent in another
  Windows session) holds port 8767. Quit that copy or free the port, then
  start ol-DeckAgent again.
- **Wrong or expired code:** codes last 10 minutes. Click **New code** or
  press **Ctrl+R** in the agent window and use the newest code. After 5
  wrong attempts pairing locks for a minute (longer if it keeps happening,
  up to 15 minutes); the agent window shows the countdown and the phone says
  how long to wait. **New code** at the PC clears the lockout, because you
  are physically there.
- **It worked, then the address changed:** the router gave the PC a new
  address. Unpair in the app, correct the prefilled IP address if needed,
  and pair again. A DHCP reservation for the PC in the router stops this
  happening.
- **CPU differs slightly from Task Manager:** both use % Processor Utility,
  but their sampling intervals are not identical, so the numbers should
  track closely rather than match every second.
- **A shortcut is dimmed:** that app was not found on the PC, for example
  Premiere or VS Code is not installed. That is the agent being honest, not
  a broken button.
- **Nothing playing / volume unavailable:** now playing comes from the
  Windows media session and is empty when nothing is playing; volume needs
  an output device. The media keys can still work.
- **Network numbers look doubled:** rates sum every active adapter, so a
  VPN tunnel can count the same traffic twice.
- **Ping shows a dash:** 1.1.1.1 did not answer ICMP, which some routers or
  ISPs block even when the internet works.
- **No progress bar or no seek:** the playing app does not report a timeline
  to Windows, or does not allow seeking. Titles and media keys still work.
- **CI line missing:** the repo must be public and written as `owner/repo`;
  offline, rate-limited or wrong names simply hide the line.
- **No cover art:** the playing app may not provide a thumbnail to Windows,
  or may attach it late. Titles and media keys still work.
- **Stop it:** click **Quit agent** or tray **Quit**; closing the window only
  hides it to the tray. The panel will show PC disconnected and reconnect
  by itself next time the agent runs, provided the phone is still paired.
