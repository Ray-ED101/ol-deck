# Security

ol-deck is designed for one trusted home network. This page states that
threat model plainly, including what it does not protect. It applies to
v0.7.8-beta.

## The short version

- Trusted home LAN only. Traffic is plain HTTP on port 8767.
- **Never port-forward port 8767**, never expose the agent to the
  internet, and never pair on untrusted Wi-Fi.
- Allow **Private** networks only in Windows Firewall.
- Prefer the normal agent. The Admin agent is elevated, and elevation is
  riskier.

## Normal and Admin agents

One codebase ships as two full agents, and choosing between them is a
security choice. They share the same pairing, configuration, port and
version; run either, not both.

- `normal\ol-DeckAgent.exe` runs with no admin rights (`asInvoker`) and
  is the recommended default.
- `admin\ol-DeckAgent-Admin.exe` is the same complete agent behind a UAC
  prompt (`requireAdministrator`). It exists only for elevated tasks,
  such as closing Task Manager, activating and closing other elevated
  apps, protected process data where Windows allows it, and the Location
  device switch. Ordinary apps launched by the Admin agent are
  de-elevated, with Task Manager as the narrow exception.

The phone's allowlist does not grow in Admin mode — authenticated, fixed
actions and agent-issued opaque IDs only, in both agents. But an elevated
network-facing program is still riskier than an unelevated one: elevation
raises what a stolen token, a hostile device already on your Wi-Fi, or an
agent bug could reach. Run the Admin agent only where its named gains are
wanted.

## What it protects

- Pairing needs the short-lived 6-digit code shown on the PC screen. The
  code works once, expires, and repeated wrong codes lock pairing out.
- After pairing, the phone holds a random token and the PC stores only a
  hash of it, so the stored value cannot simply be replayed. Removing a
  paired device at the PC revokes it.
- Endpoints are authenticated, and requests are validated at the
  boundary.
- **The phone can never send arbitrary commands, paths, arguments or
  shell input.** There is no endpoint that accepts them. It can only
  trigger fixed actions and opaque IDs the agent itself issued. PC apps
  and hotkeys are chosen and defined on the PC; their paths and
  definitions never come from the phone.
- Apps are closed gracefully, never force-killed, so an app's own
  unsaved-work prompt remains the guard.
- Editor tile previews are renders of ol-deck's own tiles, produced by
  the paired phone for the PC editor. They are not screen recording and
  involve no other app.

## What it does not protect

- Traffic is plain HTTP, not HTTPS. The pairing code and token are not
  encrypted, so someone already on your Wi-Fi could in principle observe
  them. There is no HTTPS, device discovery or QR pairing yet.
- Anyone with physical access to the unlocked PC or the paired phone can
  use the panel's controls. That is what a desk panel is.
- The Windows agent is unsigned and the APK is debug-signed, so
  SmartScreen and Android warnings are expected. Only run builds you made
  yourself or downloaded from this project's releases, check the release
  checksums, and weigh that twice before elevating one.
- This is a beta, and wider real-device testing is still needed. Do not
  run it on a network or PC where a beta LAN service is not acceptable.

One related note: if you enable LibreHardwareMonitor's loopback Remote
Web Server on port 8085 for CPU temperature, ol-deck reads it locally
only. Do not port-forward port 8085 either.

## Reporting a problem

Open a GitHub issue on this repository. Do not include pairing codes,
tokens, token hashes, your home network addresses, or screenshots showing
them. If a report would need details that should not be public yet, say so
in the issue without the details, and a private route can be arranged.
