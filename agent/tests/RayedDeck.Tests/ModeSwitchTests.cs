using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The mode switch's pure rules: the successor marker, which
/// file the other mode is, and where the published layouts keep it.
/// The UAC prompt, the token and the waiting are Windows' and the
/// agent's; a wrong sibling or a marker the web host chokes on would
/// break the switch before any of those were reached.</summary>
public class ModeSwitchTests
{
    [Fact]
    public void TheMarkerCarriesTheReplacedCopysProcessId()
    {
        Assert.Equal("--mode-switch-from=1234", ModeSwitchRules.Argument(1234));
        Assert.Equal(1234, ModeSwitchRules.PredecessorProcessId(
            [ModeSwitchRules.Argument(1234)]));
        Assert.Equal(7, ModeSwitchRules.PredecessorProcessId(
            ["--tray", "--MODE-SWITCH-FROM=7"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("--mode-switch-from=")]
    [InlineData("--mode-switch-from=0")]
    [InlineData("--mode-switch-from=-3")]
    [InlineData("--mode-switch-from=soon")]
    [InlineData("--tray")]
    public void AnythingElseIsNotASwitchToWaitFor(string argument) =>
        Assert.Null(ModeSwitchRules.PredecessorProcessId([argument]));

    [Fact]
    public void TheMarkerNeverReachesTheWebHost()
    {
        Assert.Equal(["--urls", "x"], StartupCommand.WithoutOwnArguments(
            ["--tray", ModeSwitchRules.Argument(42), "--urls", "x"]));
        // Well formed or not, it is ours.
        Assert.Empty(StartupCommand.WithoutOwnArguments(["--mode-switch-from=soon"]));
    }

    [Fact]
    public void TheOtherModeIsTheOtherExecutable()
    {
        Assert.Equal("ol-DeckAgent-Admin.exe",
            ModeSwitchRules.TargetExecutable(currentlyAdmin: false));
        Assert.Equal("ol-DeckAgent.exe",
            ModeSwitchRules.TargetExecutable(currentlyAdmin: true));
    }

    [Fact]
    public void ADeclinedPromptIsCancelledAndNothingElseIs()
    {
        Assert.True(ModeSwitchRules.WasCancelled(1223));
        Assert.False(ModeSwitchRules.WasCancelled(5));
        Assert.False(ModeSwitchRules.WasCancelled(740));
        Assert.False(ModeSwitchRules.WasCancelled(0));
    }

    [Fact]
    public void CiFoldersFindEachOtherFirst()
    {
        var root = Path.Combine(Path.GetTempPath(), "ol-deck");
        Assert.Equal(
            Path.Combine(root, "admin", "ol-DeckAgent-Admin.exe"),
            ModeSwitchRules.Candidates(
                Path.Combine(root, "normal"), currentlyAdmin: false)[0]);
        Assert.Equal(
            Path.Combine(root, "normal", "ol-DeckAgent.exe"),
            ModeSwitchRules.Candidates(
                Path.Combine(root, "admin"), currentlyAdmin: true)[0]);
    }

    [Fact]
    public void PublishProfileFoldersAreSiblingsToo()
    {
        var root = Path.Combine(Path.GetTempPath(), "agent");
        Assert.Contains(
            Path.Combine(root, "publish-admin", "ol-DeckAgent-Admin.exe"),
            ModeSwitchRules.Candidates(
                Path.Combine(root, "publish"), currentlyAdmin: false));
        Assert.Contains(
            Path.Combine(root, "publish", "ol-DeckAgent.exe"),
            ModeSwitchRules.Candidates(
                Path.Combine(root, "publish-admin"), currentlyAdmin: true));
    }

    [Fact]
    public void AMergedOrFlattenedFolderStillAnswersAndNothingRepeats()
    {
        var root = Path.Combine(Path.GetTempPath(), "ol-deck");
        var candidates = ModeSwitchRules.Candidates(
            Path.Combine(root, "normal"), currentlyAdmin: false);
        Assert.Contains(Path.Combine(root, "normal", "ol-DeckAgent-Admin.exe"), candidates);
        Assert.Contains(Path.Combine(root, "ol-DeckAgent-Admin.exe"), candidates);
        Assert.Equal(candidates.Count,
            candidates.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // The sibling folder before this one: a lone executable copied
        // beside this agent has none of its own folder with it.
        Assert.True(
            candidates.ToList().IndexOf(
                Path.Combine(root, "admin", "ol-DeckAgent-Admin.exe"))
            < candidates.ToList().IndexOf(
                Path.Combine(root, "normal", "ol-DeckAgent-Admin.exe")));
    }

    [Fact]
    public void TheNonAdminExecutableRunAsAdministratorSwitchesToItself()
    {
        // The mode is the token's: an elevated copy in normal/ wants
        // the ordinary executable, and its first candidate is itself,
        // to be started again without those rights.
        var root = Path.Combine(Path.GetTempPath(), "ol-deck");
        Assert.Equal(
            Path.Combine(root, "normal", "ol-DeckAgent.exe"),
            ModeSwitchRules.Candidates(
                Path.Combine(root, "normal"), currentlyAdmin: true)[0]);
    }
}
