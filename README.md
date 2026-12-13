# ol. deck

A focused desk panel: a spare Android phone in landscape showing live PC
stats and big touch controls, paired over the home network to
**ol-DeckAgent**, a small Windows program with its own window. Native
Kotlin/Compose on the phone, C# on the PC, no cloud, no account, no
telemetry, and no arbitrary commands — the phone can only trigger the
agent's fixed action ids.

On first run the phone asks for your first name and shows the panel as
"<name>. deck". Pairing is in portrait with separate IP and port boxes;
the panel itself is landscape, with swipe or bottom-navigation switching
and a volume slider that applies live while dragging. The agent window
shows the PC name, IP address and port separately, a 6-digit pairing code
that is valid for 10 minutes, and a New code button (Ctrl+R). Headline CPU
uses Windows' % Processor Utility counter, the metric Task Manager shows.
Memory turns amber at 75% and red at 90%, top processes are grouped by
app (all of an app's processes summed before ranking), the Mute control
shows the PC's current mute state, and Lock PC asks for confirmation first.

- `android/` — the native panel app. See `android/README.md`.
- `agent/` — ol-DeckAgent for Windows. See `agent/README.md`.
- `SETUP.md` — pairing, firewall notes, security limits, and troubleshooting.

## Building from a fresh clone

Android needs JDK 21, Gradle 9.8.2, and the Android SDK (platform 36):

```sh
cd android
gradle testDebugUnitTest lintDebug assembleRelease
```

The agent needs the .NET 10 SDK:

```sh
cd agent
dotnet test tests/RayedDeck.Tests -c Release
dotnet publish src/RayedDeck.Agent -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

The agent icon is generated during the build from text source in
`agent/src/RayedDeck.Agent/build/`, so no binary icon is stored in the
repository. The Android launcher icon is vector XML.

v0.2.1 is for a trusted home network only: plain HTTP on the LAN, never
port-forwarded. Read the security limits in `SETUP.md` before running it.
CI runs the Android unit tests, lint and release build, the agent core tests,
and a cross-compiled Windows publish.
