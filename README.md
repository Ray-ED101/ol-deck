# rayed. deck

A focused desk panel: a spare Android phone in landscape showing live PC
stats and big touch controls, paired over the home network to a small Windows
agent. Native Kotlin/Compose on the phone, C# on the PC, no cloud, no
account, no telemetry, and no arbitrary commands — the phone can only
trigger the agent's fixed action ids.

- `android/` — the native panel app. See `android/README.md`.
- `agent/` — the Windows agent. See `agent/README.md`.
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

v0.1 is for a trusted home network only: plain HTTP on the LAN, never
port-forwarded. Read the security limits in `SETUP.md` before running it.
CI runs the Android unit tests, lint and release build, the agent core tests,
and a cross-compiled Windows publish.
