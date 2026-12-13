# rayed. deck v0.1 — setup

Two files: `RayedDeckAgent.exe` for the Windows PC and `RayedDeck-v0.1.apk`
for the spare Android phone. Both devices must be on the same home network
(the PC can be on Ethernet while the phone is on Wi-Fi).

## 1. Run the agent on the PC

1. Double-click `RayedDeckAgent.exe`. No install and no admin rights; a
   console window opens and must stay open while you use the panel.
2. If Windows Firewall asks, allow **Private** networks only. Leave Public
   unticked.
3. The window prints the PC's local address (port `8767`) and a 6-digit
   pairing code. The code lasts 15 minutes and works once; a fresh one is
   printed automatically when it expires or is used.

Windows may show a SmartScreen warning because this personal build is not
code-signed. Only run the copy you received from this project.

## 2. Install the phone app

1. Copy `RayedDeck-v0.1.apk` to the spare phone and open it.
2. Allow installing from that app if Android asks, then install.
3. Open **rayed. deck**. It is landscape only and keeps the screen on, so
   put the phone on its stand and keep it plugged in. Do not use a phone
   with a swollen battery as an always-on panel.

## 3. Pair

Enter the address printed on the PC, like `192.168.0.10` (the port is
filled in for you), and the 6-digit code, then tap **Pair**. Home should
show the clock, CPU, memory, network, now playing, shortcuts and volume.
System and Controls are in the bottom pill.

## Security — read this once

v0.1 uses plain HTTP on your home LAN for reliability. Traffic, including
the pairing code and token, is not encrypted, so someone already on your
Wi-Fi could in principle observe it. Use it only on your own home network,
never port-forward port 8767, and never pair on untrusted Wi-Fi. The phone
can only trigger the agent's fixed actions; it can never send commands or
file paths. Unpair from the phone to revoke its token, or delete
`%LOCALAPPDATA%\RayedDeck\paired-devices.json` on the PC to unpair
everything.

## Troubleshooting

- **Can't reach the PC:** check the agent window is still open, both devices
  are on the same home network (not mobile data or a guest network), and the
  address matches what the agent printed. If the agent prints more than one
  address, use the one on the same subnet as the phone and ignore virtual
  adapters (for example VirtualBox). The PC's active connection — Ethernet
  or Wi-Fi — must be set to **Private**, not Public, or Windows Firewall
  blocks the phone even when the agent is allowed on Private networks. In
  PowerShell as Administrator, `Get-NetConnectionProfile` shows the current
  category; fix it with
  `Set-NetConnectionProfile -InterfaceAlias "<name>" -NetworkCategory Private`.
  If you dismissed the firewall prompt, also allow `RayedDeckAgent.exe` on
  Private networks in Windows Defender Firewall settings. To split agent
  problems from network problems, open
  `http://127.0.0.1:8767/api/v1/health` in the PC browser (agent healthy)
  and `http://<pc-address>:8767/api/v1/health` in the phone browser
  (reachable from the phone).
- **Wrong or expired code:** use the newest code in the agent window. After
  5 wrong attempts the code rotates and a fresh one is printed.
- **It worked, then the address changed:** the router gave the PC a new
  address. Unpair in the app and pair again with the new one. A DHCP
  reservation for the PC in the router stops this happening.
- **A shortcut is dimmed:** that app was not found on the PC, for example
  Premiere or VS Code is not installed. That is the agent being honest, not
  a broken button.
- **Nothing playing / volume unavailable:** now playing comes from the
  Windows media session and is empty when nothing is playing; volume needs
  an output device. The media keys can still work.
- **Network numbers look doubled:** rates sum every active adapter, so a
  VPN tunnel can count the same traffic twice.
- **Stop it:** press Ctrl+C in the agent window. The panel will show PC
  disconnected and reconnect by itself next time the agent runs.
