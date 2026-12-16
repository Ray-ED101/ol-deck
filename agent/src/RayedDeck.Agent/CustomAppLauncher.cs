using System.ComponentModel;
using System.Diagnostics;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>How a custom app launch ended, in words the phone may see.
/// The message names the label the phone already knows and never the
/// path, and <see cref="Outcome"/> is a fixed word for the log.</summary>
internal sealed record CustomAppLaunch(bool Ok, string Message, string Outcome);

/// <summary>How a PC app toggle ended, for the server's status code
/// and the log's fixed word. Unknown is the store's answer, before
/// this is ever asked.</summary>
internal sealed record CustomAppToggle(CustomAppToggleResponse Response, string Outcome);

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
///
/// A toggle is the other half, shared with every app tile (see
/// <see cref="AppProcesses"/>): the program's real running state from
/// the one snapshot, a graceful WM_CLOSE to its own windows where it
/// runs, and an honest still-running answer where it asks about
/// unsaved work, lives in the tray or runs with rights this agent may
/// not post to. The open-only launch stays for an older phone.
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

    /// <summary>The open-only launch an older phone uses, with the
    /// same window brought to the front as a toggle's open: a second
    /// window where the program made one, its existing single
    /// instance where Windows routed the launch there.</summary>
    public static CustomAppLaunch Launch(CustomApp app, AppProcesses processes) =>
        processes.Serialized(() =>
        {
            var before = processes.Fresh()?.Target(app.ExecutablePath);
            var (launch, _) = OpenAndActivate(app, processes, before);
            processes.Invalidate();
            return launch;
        });

    private static (CustomAppLaunch Launch, LaunchedApp? Launched) OpenAndActivate(
        CustomApp app, AppProcesses processes, AppPresence? before)
    {
        var launch = Start(app, processes);
        if (!launch.Ok)
        {
            return (launch, null);
        }

        var launched = processes.ActivateAfterLaunch(
            before?.Candidates?.Select(c => c.Handle).ToList() ?? [],
            snapshot => snapshot.Target(app.ExecutablePath));
        return (launch with
        {
            Message = AppProcesses.OpenedMessage(app.Label, launched.Activation),
        }, launched);
    }

    private static CustomAppLaunch Start(CustomApp app, AppProcesses processes)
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
            if (Elevation.IsAdmin)
            {
                // Ordinary programs stay ordinary; one whose own
                // manifest demands administrator rights is the admin
                // agent's real gain, and a de-elevation Windows would
                // not do refuses rather than lending rights.
                var launch = Elevation.StartExecutable(
                    app.ExecutablePath, string.Empty,
                    Path.GetDirectoryName(app.ExecutablePath) ?? string.Empty);
                processes.NoteLaunch(
                    "custom", launch.Route, launch.Error, launch.ProcessId is not null);
                if (launch.ProcessId is { } processId)
                {
                    WindowActivator.AllowForeground(processId);
                }

                return launch.ProcessId is null
                    ? new CustomAppLaunch(false,
                        $"{app.Label} could not be opened safely without "
                        + "administrator rights, so it was not opened with them.",
                        "de-elevation-failed")
                    : new CustomAppLaunch(true, $"{app.Label} opened.", "opened");
            }

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = app.ExecutablePath,
                // No Arguments at all: the registry holds a program, not
                // a command line, and there is nowhere for one to come from.
                UseShellExecute = false,
                // The default, said out loud: never hidden, never
                // minimised. The taskbar flash was the foreground
                // lock, not a window style.
                WindowStyle = ProcessWindowStyle.Normal,
                WorkingDirectory = Path.GetDirectoryName(app.ExecutablePath) ?? string.Empty,
            });
            if (process is not null)
            {
                WindowActivator.AllowForeground(process.Id);
            }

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

    /// <summary>Open it if it is not running, close it gracefully if
    /// it is, in the taskbar toggle's shape. A program that is gone
    /// from the disk but still running can still be closed; one that
    /// is neither gets the launch's honest refusal.</summary>
    public static CustomAppToggle Toggle(CustomApp app, AppProcesses processes) =>
        processes.Serialized(() =>
        {
            var presence = processes.Fresh()?.Target(app.ExecutablePath);
            var result = presence?.Running == true
                ? Close(app, processes, presence)
                : Open(app, processes, presence);
            processes.Invalidate();
            return result;
        });

    private static CustomAppToggle Open(
        CustomApp app, AppProcesses processes, AppPresence? before)
    {
        var (launch, launched) = OpenAndActivate(app, processes, before);
        if (!launch.Ok)
        {
            return new CustomAppToggle(
                new CustomAppToggleResponse(false, app.Id, false, launch.Message),
                launch.Outcome);
        }

        // The window waited for and brought forward, then the truth
        // from that snapshot: a launcher that hands over to another
        // program may honestly read as not running yet, and the next
        // state corrects it.
        return new CustomAppToggle(
            new CustomAppToggleResponse(true, app.Id,
                launched?.Presence?.Running == true,
                launch.Message),
            launch.Outcome);
    }

    private static CustomAppToggle Close(
        CustomApp app, AppProcesses processes, AppPresence presence)
    {
        var close = processes.Close(presence.Windows,
            snapshot => snapshot.Target(app.ExecutablePath).Running);
        return close.Status == GracefulClose.Closed
            ? new CustomAppToggle(
                new CustomAppToggleResponse(true, app.Id, false, $"{app.Label} closed."),
                "closed")
            : new CustomAppToggle(
                new CustomAppToggleResponse(false, app.Id, true,
                    AppProcesses.RefusedMessage(app.Label, close)),
                "close-refused");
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
