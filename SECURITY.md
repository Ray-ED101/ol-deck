# Security

ol. deck is designed for one trusted home network. This page states that
threat model plainly; `SETUP.md` and `agent/README.md` have the details.

## What it protects

- Pairing needs the 6-digit code shown on the PC screen. Codes are
  cryptographically random, expire after 10 minutes, work once, and repeated
  wrong codes lock pairing with escalating backoff.
- After pairing the phone holds a random token; the PC stores only its
  SHA-256 hash, so the file on disk cannot be replayed. Removing a device in
  the agent window revokes it immediately.
- The phone can only trigger fixed action ids, set a volume level, seek,
  select a media session by an opaque id, open a program chosen at the PC,
  and send a fixed Windows shortcut or a hotkey defined in the PC editor,
  each by an opaque id the agent issued. There is no endpoint that accepts
  a shell command, a hotkey definition, a file path, a host to ping, or
  arguments; a PC app launch and a command run read no body at all, and
  paths and hotkey definitions never leave the PC. Shutdown and restart are
  deliberately absent.
- Request bodies are capped and validated at the boundary; the synced
  panel config alone may be 256 KiB, sized for the worst valid layout
  and checked strictly whole. Placing any tile on any page, duplicates
  included, adds no field, endpoint or capability: PC apps and commands
  are still named only by opaque ids the agent issued, within the same
  registry bounds. Shortcuts are resolved from the PC's own registry,
  install folders and package list.

## What it does not protect

- Traffic is plain HTTP on the LAN, not HTTPS. The pairing code and token are
  not encrypted, so someone already on your Wi-Fi could in principle observe
  them.
- **Never port-forward port 8767**, never expose the agent to the internet,
  and never pair on untrusted Wi-Fi. Allow Private networks only in Windows
  Firewall.
- The Windows executable is not code-signed and the Android release build is
  signed with a local debug key. Only run builds you made or received from a
  source you trust.
- Anyone with physical access to the unlocked PC or the paired phone can use
  the panel's controls. That is what a desk panel is.

Two network disclosures: the agent sends one ICMP ping to the fixed address
1.1.1.1 at most every ten seconds for the ping readout, and the phone
contacts api.github.com at most every five minutes only if you set a public
repository in settings. Nothing else is sent anywhere; there is no telemetry.

## Reporting a problem

Open a GitHub issue on this repository. Do not include pairing codes, tokens,
token hashes, your home network addresses, or screenshots showing them. If a
report would need details that should not be public yet, say so in the issue
without the details and a private route can be arranged.
