namespace RayedDeck.Core;

/// <summary>How a tile's program may be started from this agent.</summary>
public enum AppLaunchRoute
{
    /// <summary>The ordinary start, in this process's own context:
    /// every launch of the non-admin agent, and a Windows scheme the
    /// shell routes in either mode.</summary>
    Direct,

    /// <summary>With the interactive person's own non-elevated token,
    /// so an ordinary program opened from the admin agent is an
    /// ordinary program still.</summary>
    DeElevated,

    /// <summary>With this agent's administrator rights: the one fixed
    /// Windows program that auto-elevates, or a program Windows said
    /// itself requires administrator rights.</summary>
    Elevated,

    /// <summary>Not at all: de-elevation failed for another reason,
    /// and an ordinary program is never quietly given administrator
    /// rights as a fallback.</summary>
    Refuse,
}

/// <summary>
/// One agent in two executables, and what each mode may do.
///
/// ol-DeckAgent.exe and ol-DeckAgent-Admin.exe are the same code,
/// the same pairing, layouts, port, protocol and version; the only
/// difference Windows is told about is the manifest, and the mode
/// here is read from the token the process really holds, never from
/// its file name — a non-admin executable run as administrator is
/// in admin mode and says so, and nothing can claim rights it does
/// not have. One copy runs at a time across both, by the same
/// session mutex and events.
///
/// Admin mode is a network-facing elevated process, and the
/// non-admin executable is the safer default: that is said in the
/// window and the documentation, not buried. What elevation really
/// buys is narrow and named — an elevated program's window can be
/// brought forward and asked gracefully to close, protected
/// processes Windows will describe to an administrator join the
/// process rows, the location device switch can be turned on where
/// no policy locks it, and a program whose own manifest demands
/// administrator rights can be opened. It does not buy a CPU
/// temperature (that is a kernel driver, not a privilege), a
/// brighter monitor, a Game Bar state Windows does not publish, or
/// any new thing the phone may ask for: the authenticated opaque
/// ids and fixed actions are exactly the non-admin ones, with no
/// shell, path, argument, registry value or process kill arriving
/// from the phone in either mode.
/// </summary>
public static class AgentModeRules
{
    public static string ModeName(bool admin) => admin ? "Admin" : "Non-admin";

    /// <summary>The first route for a launch: a real executable file
    /// from the admin agent goes with the person's non-elevated
    /// token; a scheme the shell routes, and everything the
    /// non-admin agent starts, goes direct.</summary>
    public static AppLaunchRoute InitialRoute(bool admin, bool realExecutable) =>
        admin && realExecutable ? AppLaunchRoute.DeElevated : AppLaunchRoute.Direct;

    /// <summary>The route for a fixed shortcut. Task Manager is the
    /// one exception, and only in admin mode: Windows auto-elevates
    /// its own System32 Taskmgr.exe to high integrity even from the
    /// non-admin agent, so asking for it with the person's limited
    /// token does not make an ordinary program — on a real PC that
    /// start refused with something other than ERROR_ELEVATION_
    /// REQUIRED, and the Admin agent could not open the very program
    /// it exists to close. The caller still proves the exact fixed
    /// System32 file, with no arguments, before using this route.
    /// Every other fixed executable — Explorer above all, the
    /// browsers, VS Code, the Adobe apps and Notepad — stays
    /// de-elevated, and Settings and Calculator are schemes the
    /// shell routes. A PC app or taskbar pin that happens to name
    /// Task Manager gets no exception here: this is the fixed id
    /// alone.</summary>
    public static AppLaunchRoute FixedShortcutRoute(
        bool admin, string actionId, bool realExecutable) =>
        admin && realExecutable && actionId == DeckActions.TaskManager
            ? AppLaunchRoute.Elevated
            : InitialRoute(admin, realExecutable);

    /// <summary>After a de-elevated start refused: ERROR_ELEVATION_
    /// REQUIRED is the program's own manifest demanding rights this
    /// agent really holds, so that one program may go elevated; any
    /// other failure refuses whole rather than handing an ordinary
    /// program administrator rights because a token call failed.</summary>
    public static AppLaunchRoute AfterDeElevationFailure(int errorCode) =>
        errorCode == 740 ? AppLaunchRoute.Elevated : AppLaunchRoute.Refuse;

    /// <summary>The clear word for a second launch, naming the mode
    /// already running where Windows would say and never guessing
    /// where it would not. It says the part a right-clicked "run as
    /// administrator" needs said: this launch changed nothing, the
    /// copy already serving keeps its own rights, and switching
    /// modes starts with quitting it. Either executable elevated is
    /// admin mode — the Admin one only asks through its manifest —
    /// so no sentence here sends a person to a file name.</summary>
    public static string AlreadyRunningMessage(bool? runningAdmin) =>
        (runningAdmin switch
        {
            true => "ol-DeckAgent is already running in Admin mode. ",
            false => "ol-DeckAgent is already running in Non-admin mode. ",
            null => "ol-DeckAgent is already running. ",
        })
        + "This launch did not replace it, and running this copy as "
        + "administrator does not elevate the one already serving. "
        + "Quit the running agent first, then start the mode you "
        + "want; both executables share the same pairing, layouts "
        + "and port.";
}
