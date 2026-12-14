using System.Text.Json;
using RayedDeck.Core;

namespace RayedDeck.Tests;

public class CustomAppsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("rayed-deck-tests-").FullName;
    private string FilePath => Path.Combine(_dir, "custom-apps.json");

    private const string Obs = @"C:\Program Files\obs-studio\bin\64bit\obs64.exe";
    private const string Discord = @"C:\Users\Rayed\AppData\Local\Discord\Discord.exe";

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void IdsAreOpaqueRandomAndOneShape()
    {
        var ids = Enumerable.Range(0, 100).Select(_ => CustomAppRules.NewId()).ToList();
        Assert.All(ids, id => Assert.True(CustomAppRules.IsValidId(id)));
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.Equal(32, id.Length));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("obs")]
    [InlineData("0123456789ABCDEF0123456789abcdef")] // uppercase was never issued
    [InlineData("0123456789abcdef0123456789abcde")] // 31
    [InlineData("0123456789abcdef0123456789abcdef0")] // 33
    [InlineData("0123456789abcdef0123456789abcdeg")] // g is not hex
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData("../../etc/passwd")]
    public void AnythingNotIssuedHereIsNotAnId(string? id) =>
        Assert.False(CustomAppRules.IsValidId(id));

    [Theory]
    [InlineData(@"C:\Program Files\obs-studio\bin\64bit\obs64.exe")]
    [InlineData(@"C:\Tools\Thing.EXE")]
    [InlineData(@"\\nas\tools\thing.exe")]
    [InlineData("C:/Tools/thing.exe")]
    public void ProgramsAreExecutablePaths(string path) =>
        Assert.True(CustomAppRules.IsExecutablePath(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"C:\Tools\run.bat")]
    [InlineData(@"C:\Tools\run.cmd")]
    [InlineData(@"C:\Tools\run.ps1")]
    [InlineData(@"C:\Tools\OBS.lnk")]
    [InlineData(@"C:\Tools\thing.exe --flag")]
    [InlineData("\"C:\\Tools\\thing.exe\"")]
    [InlineData("https://example.com/thing.exe")]
    [InlineData(@"C:\.exe")]
    [InlineData(".exe")]
    [InlineData("C:\\Tools\\thi\nng.exe")]
    public void ScriptsShortcutsUrlsAndArgumentsAreNot(string? path) =>
        Assert.False(CustomAppRules.IsExecutablePath(path));

    [Fact]
    public void DefaultLabelPrefersDescriptionThenProductThenFileName()
    {
        Assert.Equal("OBS Studio",
            CustomAppRules.DefaultLabel("OBS Studio", "OBS", "obs64"));
        // Half of System32 has this product name; the description is the program.
        Assert.Equal("Notepad",
            CustomAppRules.DefaultLabel("Notepad", "Microsoft Windows Operating System", "notepad"));
        Assert.Equal("Discord", CustomAppRules.DefaultLabel(null, "Discord", "Discord"));
        Assert.Equal("Discord", CustomAppRules.DefaultLabel("  ", "", "Discord"));
        Assert.Equal("my cool app", CustomAppRules.DefaultLabel(null, null, "my_cool-app"));
        Assert.Equal("obs64", CustomAppRules.DefaultLabel(null, null, "obs64.exe"));
        Assert.Equal("App", CustomAppRules.DefaultLabel(null, null, null));
        Assert.Equal("App", CustomAppRules.DefaultLabel("\u0001", null, "  "));
    }

    [Fact]
    public void LabelsAreCleanedCappedAndNeverBlank()
    {
        Assert.Equal("OBS Studio", CustomAppRules.CleanLabel("  OBS\t  Studio  "));
        Assert.Null(CustomAppRules.CleanLabel("   "));
        Assert.Null(CustomAppRules.CleanLabel("\u0001\u202e"));
        var capped = CustomAppRules.CleanLabel(new string('a', 80));
        Assert.Equal(CustomAppRules.MaxLabelLength, capped!.Length);
    }

    [Fact]
    public void AddedAppsPersistWithStableIdsAndThePhoneSeesNoPath()
    {
        var store = new CustomAppStore(FilePath);
        Assert.Equal(CustomAppAddResult.Added, store.TryAdd(Obs, "OBS", out var obs));
        Assert.Equal(CustomAppAddResult.Added, store.TryAdd(Discord, "Discord", out var discord));
        Assert.NotNull(obs);
        Assert.True(CustomAppRules.IsValidId(obs.Id));
        Assert.NotEqual(obs.Id, discord!.Id);

        // The wire shape, exactly: ids and labels, nothing about the disk.
        var wire = JsonSerializer.Serialize(
            new CustomAppsResponse(store.States()),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Assert.Contains("\"apps\"", wire);
        Assert.Contains(obs.Id, wire);
        Assert.Contains("\"label\":\"OBS\"", wire);
        Assert.DoesNotContain("obs64", wire);
        Assert.DoesNotContain("Program Files", wire);
        Assert.DoesNotContain(".exe", wire);

        var reopened = new CustomAppStore(FilePath);
        Assert.Null(reopened.LoadWarning);
        Assert.Equal([obs.Id, discord.Id], reopened.States().Select(a => a.Id));
        Assert.Equal(["OBS", "Discord"], reopened.States().Select(a => a.Label));
        Assert.Equal(Obs, reopened.Lookup(obs.Id).App!.ExecutablePath);
    }

    [Fact]
    public void NoAppsIsAnEmptyListNotAnError()
    {
        var store = new CustomAppStore(FilePath);
        Assert.Empty(store.States());
        Assert.Null(store.LoadWarning);
        Assert.Equal("{\"apps\":[]}", JsonSerializer.Serialize(
            new CustomAppsResponse(store.States()),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    [Fact]
    public void LookupSeparatesMalformedUnknownAndFound()
    {
        var store = new CustomAppStore(FilePath);
        store.TryAdd(Obs, "OBS", out var obs);

        Assert.Equal(CustomAppLookupStatus.MalformedId, store.Lookup("obs").Status);
        Assert.Equal(CustomAppLookupStatus.MalformedId, store.Lookup(Obs).Status);
        Assert.Equal(CustomAppLookupStatus.MalformedId, store.Lookup(null).Status);
        Assert.Equal(CustomAppLookupStatus.MalformedId,
            store.Lookup(obs!.Id.ToUpperInvariant()).Status);
        // Well-shaped but never registered, and removed, are the same 404.
        Assert.Equal(CustomAppLookupStatus.Unknown,
            store.Lookup(CustomAppRules.NewId()).Status);
        Assert.Equal(CustomAppLookupStatus.Found, store.Lookup(obs.Id).Status);
        Assert.True(store.Remove(obs.Id));
        Assert.Equal(CustomAppLookupStatus.Unknown, store.Lookup(obs.Id).Status);
        Assert.False(store.Remove(obs.Id));
    }

    [Fact]
    public void DuplicatesScriptsBlankLabelsAndTheCapAreRefused()
    {
        var store = new CustomAppStore(FilePath);
        Assert.Equal(CustomAppAddResult.InvalidPath,
            store.TryAdd(@"C:\Tools\run.ps1", "Script", out _));
        Assert.Equal(CustomAppAddResult.InvalidLabel, store.TryAdd(Obs, "  ", out _));
        Assert.Equal(CustomAppAddResult.Added, store.TryAdd(Obs, "OBS", out _));
        // The same program in Windows' other spellings is the same program.
        Assert.Equal(CustomAppAddResult.Duplicate,
            store.TryAdd(Obs.ToUpperInvariant(), "OBS again", out _));
        Assert.Equal(CustomAppAddResult.Duplicate,
            store.TryAdd(Obs.Replace('\\', '/'), "OBS again", out _));
        Assert.Single(store.Apps);

        for (var i = store.Apps.Count; i < CustomAppRules.MaxApps; i++)
        {
            Assert.Equal(CustomAppAddResult.Added,
                store.TryAdd($@"C:\Tools\app{i}.exe", $"App {i}", out _));
        }

        Assert.Equal(CustomAppAddResult.Full,
            store.TryAdd(@"C:\Tools\one-more.exe", "One more", out _));
        Assert.Equal(CustomAppRules.MaxApps, new CustomAppStore(FilePath).Apps.Count);
    }

    [Fact]
    public void ACollidingIdIsNeverIssuedTwice()
    {
        var issued = new Queue<string>([
            "0123456789abcdef0123456789abcdef",
            "0123456789abcdef0123456789abcdef", // the collision
            "fedcba9876543210fedcba9876543210",
        ]);
        var store = new CustomAppStore(FilePath, issued.Dequeue);
        store.TryAdd(Obs, "OBS", out var first);
        store.TryAdd(Discord, "Discord", out var second);
        Assert.NotEqual(first!.Id, second!.Id);
        Assert.Equal("fedcba9876543210fedcba9876543210", second.Id);
    }

    [Fact]
    public void RenameKeepsTheIdSoTilesKeepWorking()
    {
        var store = new CustomAppStore(FilePath);
        store.TryAdd(Obs, "OBS", out var obs);
        Assert.True(store.Rename(obs!.Id, "  Stream  "));
        Assert.False(store.Rename(obs.Id, " "));
        Assert.False(store.Rename(CustomAppRules.NewId(), "Nope"));

        var reopened = new CustomAppStore(FilePath);
        Assert.Equal("Stream", reopened.States().Single().Label);
        Assert.Equal(obs.Id, reopened.States().Single().Id);
    }

    [Fact]
    public void CorruptStoreIsPreservedNotWipedAndTheAgentStarts()
    {
        File.WriteAllText(FilePath, "not json { obs");
        var store = new CustomAppStore(FilePath);

        Assert.Empty(store.Apps);
        Assert.NotNull(store.LoadWarning);
        Assert.DoesNotContain(_dir, store.LoadWarning);
        Assert.Equal("not json { obs", File.ReadAllText(FilePath + ".corrupt"));

        // Adding again works, and the preserved original is still there.
        Assert.Equal(CustomAppAddResult.Added, store.TryAdd(Obs, "OBS", out _));
        Assert.Equal("not json { obs", File.ReadAllText(FilePath + ".corrupt"));
        Assert.Single(new CustomAppStore(FilePath).Apps);
    }

    [Fact]
    public void ASecondCorruptStoreNeverDestroysTheFirstOriginal()
    {
        File.WriteAllText(FilePath + ".corrupt", "the first original");
        File.WriteAllText(FilePath, "broken again {");
        _ = new CustomAppStore(FilePath);
        Assert.Equal("the first original", File.ReadAllText(FilePath + ".corrupt"));
        Assert.Equal("broken again {", File.ReadAllText(FilePath + ".corrupt-2"));
    }

    [Fact]
    public void HandEditedEntriesThatBreakTheRulesAreLeftOut()
    {
        var good = CustomAppRules.NewId();
        File.WriteAllText(FilePath, $$"""
            [
              { "Id": "{{good}}", "Label": "OBS", "ExecutablePath": "C:\\Tools\\obs64.exe" },
              { "Id": "{{good}}", "Label": "Same id", "ExecutablePath": "C:\\Tools\\other.exe" },
              { "Id": "{{CustomAppRules.NewId()}}", "Label": "Script", "ExecutablePath": "C:\\Tools\\run.ps1" },
              { "Id": "not-an-id", "Label": "Bad id", "ExecutablePath": "C:\\Tools\\bad.exe" },
              { "Id": "{{CustomAppRules.NewId()}}", "Label": "  ", "ExecutablePath": "C:\\Tools\\blank.exe" },
              { "Id": "{{CustomAppRules.NewId()}}", "Label": "Duplicate", "ExecutablePath": "c:\\tools\\OBS64.EXE" },
              null
            ]
            """);

        var store = new CustomAppStore(FilePath);
        Assert.Equal("OBS", store.Apps.Single().Label);
        Assert.NotNull(store.LoadWarning);
        // Loading alone rewrites nothing; the file stays inspectable.
        Assert.Contains("Script", File.ReadAllText(FilePath));
    }

    [Fact]
    public void AFailedSaveChangesNothingInMemory()
    {
        var store = new CustomAppStore(FilePath);
        store.TryAdd(Obs, "OBS", out _);
        // A directory where the temp file has to go: the save cannot land.
        Directory.CreateDirectory(FilePath + ".tmp");

        var failure = Record.Exception(() => store.TryAdd(Discord, "Discord", out _));
        Assert.True(failure is IOException or UnauthorizedAccessException);
        Assert.Equal("OBS", store.Apps.Single().Label);
    }
}
