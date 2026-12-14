# Changelog

All versions so far were built on 2026-12-13. v0.1, v0.2 and v0.2.1 were
published to GitHub that day. v0.3 through v0.3.3 were local builds made for
real-device testing and were first published to GitHub as part of the v0.3.4
source, so there are no separate GitHub commits for them.

## v0.3.4 - 2026-12-13

Multiple media sources, after a bug found on a real device: pausing the
latest media made Now Playing jump back to another app, with no way to
switch. Not yet through a full real-device pass.

- The agent enumerates every Windows media session instead of asking Windows
  for its one current pick.
- Auto follows what is playing and stays on the last shown source when
  nothing is; a switch on the card pins a preferred source when two or more
  exist.
- Play/pause, next, previous, seek, timeline and artwork target the shown
  session. Global media keys remain only when there is no session or the API
  is unavailable.
- Sessions are named to the phone by opaque agent-issued ids only. Same-app
  session identity limits are documented in `agent/README.md`.

## v0.3.3 - 2026-12-13 (local build)

Android-only customization pack; works with the v0.3.2 agent.

- Settings became a full-screen portrait screen that returns to the same
  landscape page.
- Accent colour, Black / Soft dark / OLED minimal themes, card corners, text
  size, start page, header toggles, idle dim level, sustained-load alert
  level, and date and GitHub CI toggles.

## v0.3.2 - 2026-12-13 (local build)

Answers real-device feedback that the screen felt cramped and controls
lagged.

- Navigation buttons removed: swipe only, page dots, System / Home /
  Controls with Home in the middle.
- Optimistic play/pause and mute, immediate refresh after actions, and a
  short invalidated media cache in the agent, instead of waiting for the
  next poll.
- Top processes sort by true grouped CPU or RAM rankings. Per-app network
  usage is not offered because it needs admin rights on Windows; GPU sorting
  waits for a GPU monitor.
- Orderable Controls tiles and editable, orderable Home shortcuts.

## v0.3.1 - 2026-12-13 (local build)

- Phone settings, a fixed-catalogue Controls picker, Sleep PC and Display
  Off behind confirmation, and more detected apps.
- Media progress and seek where supported, real output device name, tap the
  speaker to mute, phone battery, ping, a sustained CPU/RAM alert, an
  optional public GitHub CI line, and pairing lockout with escalating
  backoff.

## v0.3 - 2026-12-13 (local build)

- Agent tray icon, optional per-user start with Windows, single instance,
  and paired-device management with immediate revocation.
- Real Windows media artwork, idle dimming, CPU graph gridlines, clearer
  process names and percentages, and storage warning colours.

## v0.2.1 - 2026-12-13

- Cards use their space: a real Home CPU sparkline, memory warning colours,
  a custom volume slider, processes grouped by app, drawn icons, mute state,
  and Lock PC confirmation.
- CI gained the agent formatting check.

## v0.2 - 2026-12-13

- Renamed to ol. deck / ol-DeckAgent, first-name prompt, portrait pairing
  with separate IP and port boxes, and the last address prefilled after
  unpairing.
- Live volume while dragging, Task Manager's % Processor Utility CPU metric,
  swipeable pages, and a windowed agent with a 10-minute pairing code and a
  New code shortcut.
- Confirmed on the author's real phone and PC. It does not install in place
  over v0.1 because the signing key changed.

## v0.1 - 2026-12-13

- First native Kotlin/Compose landscape panel and C# Windows agent: pairing
  with a single-use code and hashed token, live stats, media and volume, and
  fixed shortcuts behind an action allowlist.
