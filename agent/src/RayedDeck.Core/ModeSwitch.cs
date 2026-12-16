namespace RayedDeck.Core;

/// <summary>
/// Switching between the two executables, as pure rules: which file
/// the other mode is, where the published layouts keep it, and the
/// command-line marker the successor is started with.
///
/// The switch itself starts the successor first and quits the
/// current copy only once Windows has really started it. That order
/// is the point: the Admin executable's manifest asks for
/// administrator rights, and a person who says no at that prompt
/// must be left with the non-admin agent still serving, not with
/// nothing and an Explorer window. The successor, told by
/// <see cref="Argument"/> that it is one, waits for the current
/// copy to release the single-instance claim and the port instead
/// of reading as an ordinary second launch. The process id in the
/// marker names the copy being replaced for the log; the claim
/// itself is what is waited for, because a non-admin successor may
/// not even open an elevated predecessor's process to ask whether
/// it has gone.
///
/// The marker is a local command-line argument only, like
/// <c>--quit</c>: no endpoint, and nothing the phone can send,
/// reaches it, and it grants nothing — the rights are still
/// whatever Windows gave the executable's manifest, and a launch
/// carrying it against an agent that never quits simply times out.
/// </summary>
public static class ModeSwitchRules
{
    /// <summary>The successor marker, carrying the replaced copy's
    /// process id: <c>--mode-switch-from=1234</c>.</summary>
    public const string ArgumentPrefix = "--mode-switch-from=";

    public const string NonAdminExecutable = "ol-DeckAgent.exe";

    public const string AdminExecutable = "ol-DeckAgent-Admin.exe";

    /// <summary>ERROR_CANCELLED: what the shell answers when the
    /// administrator prompt is declined or dismissed. It is not a
    /// failure to report as one — nothing was quit, and the agent
    /// the person already had is the agent they still have.</summary>
    public const int CancelledErrorCode = 1223;

    public static string Argument(int processId) => $"{ArgumentPrefix}{processId}";

    /// <summary>Whether an argument is ours, well formed or not, so
    /// the web host never has to make sense of it.</summary>
    public static bool IsOwnArgument(string argument) =>
        argument.StartsWith(ArgumentPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The replaced copy's process id, or null where this
    /// launch is not a mode switch. A malformed or impossible id is
    /// not one either: waiting on a guess would hold a launch up for
    /// an agent nobody asked to replace.</summary>
    public static int? PredecessorProcessId(string[] args)
    {
        foreach (var argument in args)
        {
            if (IsOwnArgument(argument)
                && int.TryParse(argument[ArgumentPrefix.Length..], out var processId)
                && processId > 0)
            {
                return processId;
            }
        }

        return null;
    }

    /// <summary>The other mode's file, by the mode this process
    /// really holds, never by its own file name: the non-admin
    /// executable run as administrator switches to itself, started
    /// again without those rights, which is exactly right.</summary>
    public static string TargetExecutable(bool currentlyAdmin) =>
        currentlyAdmin ? NonAdminExecutable : AdminExecutable;

    public static bool WasCancelled(int nativeErrorCode) =>
        nativeErrorCode == CancelledErrorCode;

    /// <summary>
    /// Where the other executable may be, best first. The published
    /// layouts are two whole self-contained folders side by side —
    /// <c>normal/</c> and <c>admin/</c> from CI, <c>publish/</c> and
    /// <c>publish-admin/</c> from the publish profiles — so the
    /// sibling folder is asked before this one: a lone executable
    /// copied beside this agent has none of its own folder with it
    /// and would not open. This folder and then the parent stay as
    /// fallbacks for a person who merged or flattened the folders
    /// themselves. Full paths, each once, so the caller only asks
    /// which exist.
    /// </summary>
    public static IReadOnlyList<string> Candidates(string currentDirectory, bool currentlyAdmin)
    {
        var wanted = TargetExecutable(currentlyAdmin);
        var siblings = currentlyAdmin
            ? new[] { "normal", "publish" }
            : new[] { "admin", "publish-admin" };
        var candidates = siblings
            .Select(sibling => Path.Combine(currentDirectory, "..", sibling, wanted))
            .Append(Path.Combine(currentDirectory, wanted))
            .Append(Path.Combine(currentDirectory, "..", wanted))
            .Select(Path.GetFullPath);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return candidates.Where(seen.Add).ToList();
    }
}
