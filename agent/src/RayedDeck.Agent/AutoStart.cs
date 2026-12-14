using Microsoft.Win32;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Optional auto-start through the per-user Run key: no admin rights, no
/// service, off until the user turns it on. The value starts the current
/// executable with <c>--tray</c>, so signing in brings the agent up hidden
/// in the system tray. It counts as enabled only while the registry command
/// still points at this executable — move the file and the toggle reads
/// unchecked, and turning it on again writes the new path.
/// </summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ol-DeckAgent";

    public static bool IsEnabled()
    {
        if (Environment.ProcessPath is not { } executable)
        {
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return StartupCommand.Matches(key?.GetValue(ValueName) as string, executable);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException
                                       or UnauthorizedAccessException)
        {
            // Unreadable registry reads as "not enabled" rather than
            // keeping the window from opening.
            return false;
        }
    }

    /// <summary>Turns auto-start on or off. Throws when the registry will
    /// not have it, so the window can say so instead of showing a toggle
    /// that lies.</summary>
    public static void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        var executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("Windows did not report where ol-DeckAgent is running from.");
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        run.SetValue(ValueName, StartupCommand.Build(executable), RegistryValueKind.String);
    }
}
