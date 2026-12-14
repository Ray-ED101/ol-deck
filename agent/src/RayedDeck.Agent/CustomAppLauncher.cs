using System.ComponentModel;
using System.Diagnostics;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>How a custom app launch ended, in words the phone may see.
/// The message names the label the phone already knows and never the
/// path, and <see cref="Outcome"/> is a fixed word for the log.</summary>
internal sealed record CustomAppLaunch(bool Ok, string Message, string Outcome);

/// <summary>
/// Opens a program the person at the PC chose, and nothing else.
///
/// The phone named an opaque id; the store turned it into the one
/// executable registered at the PC. The file is checked again here —
/// shape, still there, a file rather than a directory — because programs
/// get uninstalled and folders get moved, and a tile for a program that
/// is gone should say so instead of failing obscurely.
///
/// <c>UseShellExecute</c> is off on purpose. The fixed shortcuts use the
/// shell because some of them are Windows schemes (<c>ms-settings:</c>),
/// but a custom app is always a real executable file, so it is started
/// directly: no shell verbs, no file associations, no shortcut or
/// protocol handling, no arguments, and the program's own folder as its
/// working directory, which is what double-clicking it there would do.
/// It runs as the signed-in user, unelevated, exactly as the agent does.
///
/// The limits follow from that honesty. A program that demands
/// administrator rights is refused rather than prompting for elevation
/// from a phone tap; Store apps have no ordinary executable to pick, and
/// their execution aliases may not start this way; a game may insist on
/// its launcher or anti-cheat and close or hand over to it; and whether
/// a second tap opens a second window or finds the first is the
/// program's own behaviour, not something the agent fakes.
/// </summary>
internal static class CustomAppLauncher
{
    /// <summary>ERROR_ELEVATION_REQUIRED: the program's manifest demands
    /// administrator rights this unelevated agent does not have.</summary>
    private const int ElevationRequired = 740;

    /// <summary>Whether a picked or registered program is really on the
    /// disk now: the Core shape rules, a file, and not a directory that
    /// happens to be named like a program.</summary>
    public static bool IsPresent(string? executablePath) =>
        CustomAppRules.IsExecutablePath(executablePath)
        && File.Exists(executablePath)
        && !Directory.Exists(executablePath);

    public static CustomAppLaunch Launch(CustomApp app)
    {
        if (!IsPresent(app.ExecutablePath))
        {
            return new CustomAppLaunch(false,
                $"{app.Label} is no longer on this PC where it was added. " +
                "Reinstall it, or remove it in ol-DeckAgent and add it again.",
                "missing");
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = app.ExecutablePath,
                // No Arguments at all: the registry holds a program, not
                // a command line, and there is nowhere for one to come from.
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(app.ExecutablePath) ?? string.Empty,
            });
            return process is null
                ? new CustomAppLaunch(false, $"{app.Label} could not be opened.", "failed")
                : new CustomAppLaunch(true, $"{app.Label} opened.", "opened");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ElevationRequired)
        {
            return new CustomAppLaunch(false,
                $"{app.Label} needs administrator rights, so the agent will not open it. " +
                "Open it at the PC instead.",
                "elevation-required");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException
                                       or InvalidOperationException
                                       or UnauthorizedAccessException)
        {
            // The exception's own message can quote the path, so it goes
            // no further than this catch: not to the phone, not to the log.
            return new CustomAppLaunch(false, $"{app.Label} could not be opened.", "failed");
        }
    }

    /// <summary>The label the add dialog starts with, from the file's own
    /// version information where it has any (see Core for the order and
    /// the cleaning). A file Windows will not describe falls back to its
    /// name rather than failing the add.</summary>
    public static string DefaultLabel(string executablePath)
    {
        string? description = null;
        string? product = null;
        try
        {
            var version = FileVersionInfo.GetVersionInfo(executablePath);
            description = version.FileDescription;
            product = version.ProductName;
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException
                                       or UnauthorizedAccessException)
        {
            // No version information to be had; the file name will do.
        }

        return CustomAppRules.DefaultLabel(
            description, product, Path.GetFileNameWithoutExtension(executablePath));
    }
}
