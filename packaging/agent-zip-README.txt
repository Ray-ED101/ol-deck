ol-deck v0.7.8-beta - Windows agent
====================================

This zip contains two full Windows agents for ol-deck, the app that turns
a spare Android phone into a desk panel for your Windows 10/11 x64 PC
over your home Wi-Fi/LAN. This is a beta; wider real-device testing is
still needed.

Which one should I run?
-----------------------

Both folders contain the complete agent, with the same pairing,
configuration, port (8767) and version. Run EITHER one, NOT both.

  normal\ol-DeckAgent.exe
      The recommended default. Runs with no admin rights and does
      everything possible without elevation.

  admin\ol-DeckAgent-Admin.exe
      The same full agent, but elevated: Windows shows a UAC prompt at
      launch. Only needed for elevated tasks, such as closing Task
      Manager or other elevated apps, protected process data where
      Windows allows it, and the Location device switch. Ordinary apps
      it launches are de-elevated, with Task Manager as the narrow
      exception. Running elevated is riskier, so use this only if you
      need those tasks.

Before you start
----------------

1. Quit any old ol-deck agent first, using Quit in its tray menu.
   Closing the window is not enough.
2. Extract this zip to a FRESH folder. Do not extract it over an old
   copy of the agent.
3. Keep each agent folder whole. Each agent is a self-contained folder,
   not a single executable - the .exe needs the files beside it, so do
   not move or copy the .exe out on its own.
4. Update both sides together: run the new agent before, or at the same
   time as, installing the v0.7.8 APK on the phone.

First run
---------

- Windows SmartScreen may warn because the agent is unsigned. Only run a
  copy you downloaded from the ol-deck project releases or built
  yourself, and check it against the release checksums.
- If Windows Firewall asks, allow PRIVATE networks only. Leave Public
  unticked.
- The agent window shows the PC's IP address, the port (8767) and a
  short-lived 6-digit pairing code. Enter those in the phone app to
  pair.
- The agent lives in the system tray. Optional auto-start is off by
  default.

Security - please read
----------------------

ol-deck is for one trusted home network only. Traffic is plain HTTP on
LAN port 8767, so it is not encrypted.

- NEVER port-forward port 8767 or expose the agent to the internet.
- NEVER pair on untrusted Wi-Fi.
- The phone can never send arbitrary commands, paths, arguments or shell
  input - only fixed actions and IDs the agent itself issued. PC apps
  and hotkeys are chosen on the PC. That holds in both agents, but the
  Admin agent is still an elevated network-facing program, which is why
  the normal agent is the default.

Known issue
-----------

The screen-recording tile may not highlight while Game Bar is recording.
Recording itself starts and stops; the highlight detection is
evidence-based and never faked, and this is to be looked into later.

Full setup, troubleshooting and security details are in SETUP.md and
SECURITY.md in the ol-deck repository.
