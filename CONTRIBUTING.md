# Contributing

ol-deck is a small personal project, currently in beta (v0.7.8-beta), so
the bar is simple: clean code, real tests, and honest behaviour on the
panel. Bug reports from real devices are especially welcome — please
include the phone, Android version, Windows version, and whether you ran
the normal or Admin agent. Never include pairing codes or tokens.

## Build and test

Android needs JDK 21, the Android SDK platform 36, and Gradle 9.8.2
installed manually — the binary wrapper jar is not in this repository:

```sh
cd android
gradle testDebugUnitTest lintDebug assembleRelease
```

The Windows agent is WinUI 3, and WinUI tooling is Windows-only, so the
agent builds on Windows or in Windows CI. It needs the .NET 10 SDK and
MSBuild (Visual Studio). From `agent/`:

```powershell
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Restore /p:Configuration=Release /p:Platform=x64 /p:RestoreLockedMode=true
dotnet restore tests\RayedDeck.Tests\RayedDeck.Tests.csproj --locked-mode
dotnet format RayedDeck.slnx --verify-no-changes --no-restore
dotnet test tests\RayedDeck.Tests\RayedDeck.Tests.csproj --configuration Release --no-restore
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Publish /p:Configuration=Release /p:Platform=x64 /p:PublishDir=$PWD\artifacts\normal\
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Clean /p:Configuration=Release /p:Platform=x64
msbuild src\RayedDeck.Agent\RayedDeck.Agent.csproj /t:Publish /p:Configuration=Release /p:Platform=x64 /p:AgentFlavor=Admin /p:PublishDir=$PWD\artifacts\admin\
```

Clean between the normal and Admin publishes; the Admin flavour must not
reuse the normal outputs. The Core library and its tests are
platform-free, so core work can be tested without Windows.

Run the checks for the side you changed before opening a pull request,
and say plainly which ones you could not run.

## Ground rules

- Keep pure logic separate from platform code, and add tests with the
  change they cover. No fake tests or empty scaffolding.
- Never fake data on the panel. If Windows cannot provide a number — a
  temperature without a real sensor source, per-process network usage,
  recording state without evidence — show nothing and document the limit
  instead of guessing.
- The phone must never gain a way to send arbitrary commands, paths,
  arguments or shell input. New controls are fixed agent-side actions or
  opaque IDs the agent itself issued, validated strictly at the boundary,
  with PC apps and hotkeys chosen on the PC. This holds in the Admin agent
  too: elevation must not widen the phone's allowlist.
- Apps are closed gracefully, never force-killed.
- No secrets, signing keys, tokens, personal addresses or build outputs
  in the repository. Example configuration only, where configuration
  exists.
- Match the surrounding style, keep C# clean under `dotnet format`, and
  comment why, not what.
- Say what you actually verified. Passing tests are not real-device
  proof; if a change needs a real phone, PC, monitor or audio device,
  state that plainly in the pull request.
- Update the relevant README, `SETUP.md`, `SECURITY.md` and
  `CHANGELOG.md` when behaviour, the protocol or a limitation changes.
