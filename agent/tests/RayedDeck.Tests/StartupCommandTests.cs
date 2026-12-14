using RayedDeck.Core;

namespace RayedDeck.Tests;

public class StartupCommandTests
{
    private const string Exe = @"C:\Users\Rayed\ol deck\ol-DeckAgent.exe";

    [Fact]
    public void BuildQuotesThePathAndStartsInTheTray() =>
        Assert.Equal($"\"{Exe}\" --tray", StartupCommand.Build(Exe));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("C:\\bad\"path.exe")]
    public void BuildRefusesAnythingThatIsNotAPath(string path) =>
        Assert.Throws<ArgumentException>(() => StartupCommand.Build(path));

    [Fact]
    public void OnlyTheCurrentExecutableInTheTrayMatches()
    {
        Assert.True(StartupCommand.Matches(StartupCommand.Build(Exe), Exe));
        // Windows paths are case-insensitive, and so is the comparison.
        Assert.True(StartupCommand.Matches(
            "\"c:\\users\\rayed\\OL DECK\\ol-deckagent.EXE\" --TRAY", Exe));
        Assert.True(StartupCommand.Matches($"  \"{Exe}\"   --tray  ", Exe));
        // The unquoted form, for a path without spaces.
        Assert.True(StartupCommand.Matches(
            @"C:\deck\ol-DeckAgent.exe --tray", @"C:\deck\ol-DeckAgent.exe"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\"C:\\Users\\Rayed\\Downloads\\ol-DeckAgent.exe\" --tray")] // moved exe
    [InlineData("\"C:\\Users\\Rayed\\ol deck\\ol-DeckAgent.exe\"")] // no --tray
    [InlineData("\"C:\\Users\\Rayed\\ol deck\\ol-DeckAgent.exe\" --tray --extra")]
    [InlineData("\"C:\\Users\\Rayed\\ol deck\\ol-DeckAgent.exe --tray")] // unclosed quote
    [InlineData("\"\" --tray")]
    public void StaleOrForeignCommandsDoNotMatch(string? command) =>
        Assert.False(StartupCommand.Matches(command, Exe));

    [Fact]
    public void TrayArgumentIsOursAndNotTheWebHosts()
    {
        Assert.True(StartupCommand.StartsInTray(["--tray"]));
        Assert.True(StartupCommand.StartsInTray(["--urls", "x", "--TRAY"]));
        Assert.False(StartupCommand.StartsInTray([]));
        Assert.False(StartupCommand.StartsInTray(["--trayy"]));
        Assert.Equal(["--urls", "x"], StartupCommand.WithoutTrayArgument(["--tray", "--urls", "x"]));
        Assert.Empty(StartupCommand.WithoutTrayArgument(["--TRAY"]));
    }
}
