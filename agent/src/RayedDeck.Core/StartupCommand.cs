namespace RayedDeck.Core;

/// <summary>
/// The command auto-start writes into the per-user Run key, and the
/// <c>--tray</c> argument it carries. Pure string logic, kept out of the
/// Windows registry code so quoting and matching can be tested anywhere:
/// an unquoted path with spaces would start the wrong thing (or nothing)
/// at sign-in, and a moved executable must read as "not enabled" rather
/// than leaving the user thinking auto-start still works.
/// </summary>
public static class StartupCommand
{
    /// <summary>Start hidden in the system tray instead of showing the window.</summary>
    public const string TrayArgument = "--tray";

    /// <summary>Ask the running agent in this session to quit cleanly, and
    /// start nothing. This is how an installer (or a person updating the
    /// executable by hand) stops the agent before replacing it, instead
    /// of force-killing a program that has state to flush. It is a local
    /// command-line argument only: no endpoint, and nothing the phone can
    /// send, reaches it.</summary>
    public const string QuitArgument = "--quit";

    public static bool StartsInTray(string[] args) =>
        args.Any(a => string.Equals(a, TrayArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether this launch is only here to stop the running
    /// agent. It wins over <c>--tray</c>: a launch asking for both is
    /// asking for the agent to be gone, not hidden.</summary>
    public static bool RequestsQuit(string[] args) =>
        args.Any(a => string.Equals(a, QuitArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>The arguments with <c>--tray</c> removed, so the web host
    /// never has to make sense of an argument that is ours, not its.</summary>
    public static string[] WithoutTrayArgument(string[] args) =>
        args.Where(a => !string.Equals(a, TrayArgument, StringComparison.OrdinalIgnoreCase))
            .ToArray();

    /// <summary>The arguments with every argument that is ours removed,
    /// for the web host.</summary>
    public static string[] WithoutOwnArguments(string[] args) =>
        args.Where(a => !string.Equals(a, TrayArgument, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(a, QuitArgument, StringComparison.OrdinalIgnoreCase)
            && !ModeSwitchRules.IsOwnArgument(a))
            .ToArray();

    /// <summary>The Run-key command for this executable: the path quoted
    /// (paths with spaces are the norm) plus <c>--tray</c>, so signing in
    /// starts the agent hidden in the tray.</summary>
    public static string Build(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || executablePath.Contains('"'))
        {
            // A real Windows path cannot contain a quote; anything else is
            // not a path we are willing to write into the registry.
            throw new ArgumentException("Not a usable executable path.", nameof(executablePath));
        }

        return $"\"{executablePath.Trim()}\" {TrayArgument}";
    }

    /// <summary>
    /// True only when a registry command starts exactly this executable,
    /// hidden in the tray. A stale command left by a moved or renamed
    /// executable, or one without <c>--tray</c>, does not match, so the
    /// toggle shows unchecked and turning it on rewrites the current path.
    /// Paths compare case-insensitively, the way Windows treats them.
    /// </summary>
    public static bool Matches(string? command, string executablePath)
    {
        if (Parse(command) is not { } parsed)
        {
            return false;
        }

        return string.Equals(parsed.Path, executablePath.Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(parsed.Arguments, TrayArgument, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Splits a Run-key command into its executable and the rest.
    /// Handles the quoted form we write and the unquoted form a person
    /// might type by hand; returns null for anything unusable.</summary>
    private static (string Path, string Arguments)? Parse(string? command)
    {
        var text = command?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text[0] == '"')
        {
            var closing = text.IndexOf('"', 1);
            if (closing <= 1)
            {
                return null;
            }

            return (text[1..closing], text[(closing + 1)..].Trim());
        }

        var space = text.IndexOfAny([' ', '\t']);
        return space < 0 ? (text, string.Empty) : (text[..space], text[space..].Trim());
    }
}
