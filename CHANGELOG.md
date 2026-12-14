# Changelog

v0.1 through v0.3.4 were built on 2026-12-13; v0.4, v0.4.1, v0.4.2, v0.5, v0.5.1, the v0.6.0 agent draft and v0.6.1 followed on 2026-12-14. v0.1, v0.2 and v0.2.1 were
published to GitHub that day. v0.3 through v0.3.3 were local builds made for
real-device testing and were first published to GitHub as part of the v0.3.4
source, so there are no separate GitHub commits for them. v0.4 through
v0.6.0 were likewise local builds first published as part of the v0.6.1
beta source, without separate GitHub commits for each version.

## v0.6.1 - 2026-12-14 (beta, both sides)

Real-PC screenshots proved the v0.6 WPF agent renders modern and dark
with the real layout, logos and sync. The feedback was three things:
the editor's PAGE selector wrapped "Controls" over two lines, any card
or tile should be placeable anywhere any number of times, and a note
line starting "- " should become a bullet. Update the phone and agent
together. Internal ids, the codec shape and its version are unchanged;
the v0.6.1 WPF and Compose changes are tested and built locally, not
yet runtime tested.

- All 17 tile kinds are valid on System, Home and Controls, duplicates
  of every kind included, each with a unique instance id and independent
  configuration. The built-in catalogue is 12 - Clock, CPU, Memory,
  Network, Now playing, Shortcuts, Volume, CPU history, Memory
  (detailed), Storage, Network (large) and Top processes, the
  parenthetical words appearing only in catalogue and inspector labels,
  never placed titles. Both editors always offer the full catalogue and
  adding never removes an entry. The phone Shortcuts sheet edits the
  selected card, and duplicate volume and seek cards keep their own
  drag state. Overlap, grid, size, config and security rules, defaults,
  reset and migration are unchanged.
- Grid space is the practical limit: 48x24 with an 8x8 minimum holds at
  most 18 tiles a page, under the 32-a-page validation safety bound.
  The panel-config cap rose from 64 to 256 KiB because the worst valid
  synced-plus-pending document, agent-escaped, is 198,789 bytes (a
  99,392-byte upload) against a 262,144-byte cap. Registry and text
  bounds remain: 24 PC apps, 24 custom hotkeys beside 12 built-in
  shortcuts, four distinct actions within one Shortcuts card, 140
  characters for a note.
- Only the WPF PAGE selector's third button now says "Control", on one
  line, whole buttons wrapping at narrow widths. The canvas page name,
  reset hint, Start page dropdown, validation error and every phone
  label still say "Controls".
- Note text is preserved raw. A line exactly beginning "- " renders as
  a bullet with a hanging indent on the phone and in the PC preview;
  ordinary, blank, "-x" and "-" lines are unchanged. Phone note entry
  is multiline, with hints in both editors. A long note in a small
  phone tile clips at the card edge; the PC preview is bounded with an
  ellipsis or clip. Subtitle overrides behave as before.
- Mixed versions never silently drop or trim a layout. An older agent
  refuses a duplicate or cross-page upload (or one past 64 KiB) with a
  400 and the phone keeps its local layout untouched, re-offering only
  on change or restart - but a pending old PC editor save could
  supersede phone duplicates, so update both together and do not leave
  an old save pending. A new agent queues a duplicate edit whole; an
  older phone will not apply or acknowledge it, so it stays queued.

## v0.6.0 - 2026-12-14 (local agent-only draft, not published)

The whole Windows agent interface moved from WinForms to code-only C# WPF,
after the v0.5 editor still looked outdated with cut-off boxes. The phone
stays v0.5.1; the protocol, stores and security model are unchanged, and
every v0.5.1 function is carried over.

- Main window, pairing, paired devices, layout editor, tile library,
  inspector, appearance, conflict and confirmation dialogs, PC app and
  hotkey flows and the colour picker are all WPF in one visual language:
  black, ink rounded cards, white readable text, the panel's blue. No XAML
  files - markup compilation does not cross-compile from Linux, so the
  control templates are a string parsed at run time, with plainer code-built
  styles if that ever failed. WinForms remains only for the tray icon
  (dark-styled menu) and program icon extraction.
- Cutoffs are answered by construction and by tested rules: WPF
  device-independent units absorb display scaling, windows and their
  minimums clamp to the work area, editor columns always add up to the real
  window width, content scrolls, text wraps or ellipsizes with a tooltip,
  and dialog actions sit outside the scrolling message. Pure tests cover
  100-200% work areas and narrow windows. The WPF windows are
  cross-compiled, not runtime tested; the real-PC pass decides.
- The self-contained single file grows, because WPF's native libraries ride
  inside it. Task Manager "End task" now hides to the tray like the close
  button; Quit remains in the window, the tray and `--quit`.

## v0.5.1 - 2026-12-14 (local build, not published)

Real-device fixes to the PC editor, plus command tiles. The v0.5 editor
worked, but changing the accent colour crashed the agent, tab labels were
invisible, boxes and the conflict dialog's buttons were cut off, the tile
library was one scroll box, and the interface looked outdated with hard to
read text.

- The accent crash had no stack trace, but every accent path disposed the
  control whose event was still running through a synchronous inspector
  rebuild. Rebuilds are now deferred and coalesced until the event returns,
  colour fields update in place, fonts are shared, and UI exceptions are
  logged by type and site and shown plainly instead of taking the agent
  down silently.
- The editor and agent window are redrawn in native WinForms: black and ink
  rounded cards and buttons, labelled tabs, larger higher-contrast text,
  dark dropdowns, scrollbars and title bar. Columns always fit the window,
  the library and inspector scroll, and dialogs size to their content, so
  Reload, Overwrite and Cancel are all visible at 100-150% scaling.
- The tile library has six sections - Cards, Actions, Stats, PC apps,
  Commands and Notes. PC app management moved into the editor's PC apps
  section; the main window no longer duplicates it, and existing apps,
  ids and logos are untouched.
- Command tiles: 12 fixed Windows shortcuts (region and full screenshot,
  Game Bar, start/stop recording, recording microphone, Game Bar
  screenshot, Task View, show desktop, emoji panel, clipboard history,
  search, settings) plus up to 24 custom hotkeys defined only in the PC
  editor (modifiers plus one bounded key). No shell, paths, arguments,
  typing, sequences or macros; the phone sends only an opaque id, and
  success says the shortcut was sent, never that recording started. Game
  Bar must be enabled and recording needs a recordable window. An older
  agent leaves command tiles dimmed honestly; an older phone does not
  know the new tile kind and falls back that page whole.

## v0.5 - 2026-12-14 (local build, not published)

The PC editor, both sides. Not yet through a real phone and PC pass; the
WinForms editor is cross-compiled and unit tested, not runtime tested.

- The agent window gains **Edit layout**: a native WinForms editor with
  pages and a tile library on the left, the landscape phone in the middle
  and a tile inspector plus appearance on the right. Mouse drag to move or
  swap at each card's own size (the full Kotlin engine mirrored in C#,
  band reflow included, impossible swaps refused with a reason), corner
  resize, add/remove, undo, reset page, revert draft, Save to phone.
- Every user text is editable there: deck name, every tile title and
  subtitle, note text, action and PC app labels, the Shortcuts card's four
  button labels. Live measurements, the time, song and artist, process and
  drive names stay real. Custom accent colour (presets, picker or hex)
  alongside the v0.4.2 stress colours, theme, corners, text size, start
  page, header toggles, clock, dimming, alert level and GitHub CI.
- Authenticated per-device config sync: the phone is the initial source of
  truth and uploads on connect and on change; the editor edits the last
  synced copy (offline included, queued and labelled), Save queues a new
  revision, and the phone applies and acknowledges it within about two
  seconds. A phone change while the editor was open is a Reload /
  Overwrite / Cancel choice, never a silent overwrite. Strict validation
  both sides, 64 KiB cap, atomic apply, phone-picked logo ids preserved
  (placeholder in the PC preview; no logo image sync). An older agent or
  phone simply has no editor sync. Plain HTTP on the home LAN, as before.

## v0.4.2 - 2026-12-14 (local build, not published)

Android-only; the v0.4.1 agent is unchanged.

- The CPU graph (Home, System history and a custom CPU graph tile) now
  colours only the pieces of history that were stressed: the warning
  colour at a rounded 75-89%, the critical colour at 90% and over, split
  at the interpolated crossings between polls. Calm history never flips
  because the current poll is hot, and the network graph stays the accent,
  having no honest stress scale.
- Both stress colours are customizable in Settings under Appearance:
  presets, red/green/blue sliders and a #RRGGBB field, separately for
  warning and critical, defaulting to the shipped amber and red with a
  reset. They apply to the CPU graph and meter, memory and storage, custom
  usage stat tiles and the sustained-load banner; CI, battery, error and
  destructive colours do not move.
- A sustained CPU/memory alert plays the phone's default notification
  sound once when its episode begins and dismisses itself after 10
  seconds. The same episode never sounds or reappears; a metric joining
  later is its own episode with its own sound and ten seconds, and only a
  cleared level plus a fresh thirty hot seconds can raise it again. Silent
  or vibrate mode and a muted notification stream stay quiet; no
  permission and no posted notification.

## v0.4.1 - 2026-12-14 (local build, not published)

Two real-device fixes to the editor.

- Swapping cards of different shapes no longer exchanges their rectangles:
  each card keeps its own width and height, so the shapes visibly trade
  places. The engine first searches for placements of just the two cards,
  then allows one bounded row/column band reflow; a swap that cannot fit at
  kept sizes is refused with a hint, never secretly resized.
- PC app tiles show the program's real logo, extracted by the agent from
  the PC-chosen `.exe` and served by opaque id (no path). Action and PC
  app tiles can also use your own image from the phone photo picker, with
  no storage permission; predefined drawn icons remain.

## v0.4 - 2026-12-14 (local build, not published)

The layout editor and custom tiles, plus the agent setup pack. Built and
tested locally; not published, and still awaiting a real phone and PC pass.

- Every page is a 48x24 grid of tile instances, edited in landscape from
  Settings: drag to move or swap only, resize clamped at neighbours and
  limits, remove/add, undo, reset page or all, per-page versioned
  persistence with corrupt-page fallback. Defaults preserve the shipped
  panel and migrate the old Controls and Home shortcut choices; Controls
  is no longer exactly eight, and Settings has no pickers or order arrows.
- Custom action, stat, note and PC app tiles, configured before first-fit
  placement, duplicates allowed. No shell, path, URL or arguments from the
  phone: PC apps are chosen in the agent window (up to 24, `.exe` only) and
  named by opaque id and label. An older agent keeps the local tiles and
  says PC app tiles need an update.
- Agent: Public-network warning, Copy IP / IP:port, bounded log and Copy
  diagnostics, clean `--quit`, encoded publish settings, PC app picker,
  rename and remove. The VPN network double-count was looked at and left
  alone rather than claimed fixed without a real VPN to verify on.
- Not in v0.4: GPU, per-app volume, HTTPS/QR, discovery, installer,
  templates, import/export, wallpapers, unlimited pages, cross-page moves,
  or editing a custom tile's config after adding it (Shortcuts excepted).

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
