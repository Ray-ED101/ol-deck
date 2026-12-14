# Contributing

This is a small personal project, so the bar is simple: clean code, real
tests, and honest behaviour on the panel.

## Build and test

Android needs JDK 21, Gradle 9.8.2 installed manually (the wrapper jar is not
in this repository), and the Android SDK platform 36:

```sh
cd android
gradle testDebugUnitTest lintDebug assembleRelease
```

The agent needs the .NET 10 SDK:

```sh
cd agent
dotnet format RayedDeck.slnx --verify-no-changes
dotnet test tests/RayedDeck.Tests -c Release
```

CI runs the same checks, plus a cross-compiled Windows publish.

## Ground rules

- Keep pure logic separate from platform code, and add tests with the change
  they cover. No fake tests or empty scaffolding.
- Never fake data on the panel. If Windows cannot provide a number without
  admin rights, or an app reports no timeline, show nothing and document the
  limit instead of guessing.
- The phone must never gain a way to send commands, paths, app ids or
  arguments. New controls are fixed agent-side action ids, validated at the
  boundary.
- No secrets, signing keys, tokens, personal addresses or build outputs in
  the repository. Example configuration only, where configuration exists.
- Kotlin warnings are errors in this project; C# must pass `dotnet format`.
  Match the surrounding style and comment why, not what.
- Update the relevant README, `SETUP.md` and `CHANGELOG.md` when behaviour,
  the protocol or a limitation changes.
