# ol. deck v0.2.1 — setup

Two files: `ol-DeckAgent.exe` for the Windows PC and `ol-deck-v0.2.1.apk`
for the spare Android phone. Both devices must be on the same home network
(the PC can be on Ethernet while the phone is on Wi-Fi).

> **Upgrading:** v0.2.1 installs over v0.2 in place, keeping your first
> name and pairing. It is signed with a different debug key from the
> supplied v0.1 APK, though, so Android will not install it over v0.1:
> uninstall the old phone app first, install v0.2.1, enter your
> first name, and pair again. Uninstalling removes the phone's stored token.
> The PC agent keeps its existing paired-device store, but the reinstalled
> phone still needs a fresh pairing code.

## 1. Run the agent on the PC

1. Double-click `ol-DeckAgent.exe`. No install and no admin rights; a normal
   window opens and must stay open while you use the panel.
2. If Windows Firewall asks, allow **Private** networks only. Leave Public
   unticked.
3. The window shows the PC name, its **IP address** and **port** separately,
   any other local addresses labelled by adapter, and a 6-digit pairing
   code. The code is valid for **10 minutes** and works once. Use
   **New code** or press **Ctrl+R** to replace it; generating a new code
   invalidates the old one. An expired code stays expired until you generate
   a new one at the PC.

Windows may show a SmartScreen warning because this personal build is not
code-signed. Only run the copy you received from this project.

## 2. Install the phone app

1. Copy `ol-deck-v0.2.1.apk` to the spare phone and open it.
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
network, now playing, shortcuts and volume. Swipe left or right, or use the
bottom pill, to switch between Home, System and Controls. The volume slider
applies while you drag it. Memory turns amber at 75% and red at 90%, top
processes are grouped by app, the Mute control shows whether the PC is
currently muted, and Lock PC asks for confirmation before locking.

After unpairing, the last IP address and port remain filled in. The pairing
code and token are not kept in the boxes, so a fresh code from the PC is
always required.

## Security — read this once

v0.2.1 uses plain HTTP on your home LAN for reliability. Traffic, including
the pairing code and token, is not encrypted, so someone already on your
Wi-Fi could in principle observe it. Use it only on your own home network,
never port-forward port 8767, and never pair on untrusted Wi-Fi. The phone
can only trigger the agent's fixed actions; it can never send commands or
file paths. Unpair from the phone to revoke its token, or delete
`%LOCALAPPDATA%\RayedDeck\paired-devices.json` on the PC to unpair
everything. That folder deliberately keeps its v0.1 name so existing agent
pairings are not discarded by the rename.

## Troubleshooting

- **Can't reach the PC:** check the ol-DeckAgent window is still open, both
  devices are on the same home network (not mobile data or a guest network),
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
- **Port already in use:** another copy of the agent is probably running.
  Close the old agent window or console, then start ol-DeckAgent again.
- **Wrong or expired code:** codes last 10 minutes. Click **New code** or
  press **Ctrl+R** in the agent window and use the newest code. After 5
  wrong attempts the code rotates and the window shows the replacement.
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
- **Stop it:** click **Stop agent** or close the ol-DeckAgent window. The
  panel will show PC disconnected and reconnect by itself next time the
  agent runs, provided the phone is still paired.
