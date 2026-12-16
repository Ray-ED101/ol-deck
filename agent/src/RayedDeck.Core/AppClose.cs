namespace RayedDeck.Core;

/// <summary>
/// Why a graceful close was refused, from what Windows actually
/// answered rather than the usual reason guessed at.
///
/// The first version threw the Win32 error away and told the phone
/// the program "may be running with administrator rights" whatever
/// had happened — which is how an agent run as administrator could
/// still blame administrator rights for Task Manager. Microsoft's
/// PostMessage page is exact about the real boundary: posting is
/// subject to UIPI, a process may post only to a process of lesser
/// or equal integrity, and a blocked post fails with error 5. So
/// error 5 from a non-admin agent is the integrity boundary and the
/// admin agent is the answer; error 5 from an agent already admin
/// is a program above even it, or a protected one, and no mode of
/// this agent crosses that; a window that no longer exists (1400)
/// is a stale window, not rights at all; and anything else keeps
/// its own number in the log instead of wearing a reason nobody
/// proved. There is no answer here where the process is killed,
/// because nothing in the agent ever does that.
/// </summary>
public static class AppCloseRules
{
    public const int AccessDenied = 5; // ERROR_ACCESS_DENIED, UIPI's answer
    public const int InvalidWindow = 1400; // ERROR_INVALID_WINDOW_HANDLE

    /// <summary>The fixed word for one refused post. The agent's own
    /// mode is part of it, because the same error means opposite
    /// things either side of the integrity boundary.</summary>
    public static string RefusalWord(int error, bool agentAdmin) => error switch
    {
        AccessDenied when !agentAdmin => "higher-integrity",
        AccessDenied => "denied-while-admin",
        InvalidWindow => "window-gone",
        0 => "no-error-given",
        _ => "win32-error",
    };

    /// <summary>A token integrity level's fixed word, from its
    /// mandatory label's last sub-authority: the levels Windows
    /// defines, and unknown where the token would not be read or
    /// carries none of them. Never inferred from a file name — the
    /// ordinary executable run as administrator is high, whatever it
    /// is called.</summary>
    public static string IntegrityWord(uint? rid) => rid switch
    {
        null => "unknown",
        < 0x1000 => "untrusted",
        < 0x2000 => "low",
        < 0x3000 => "medium",
        < 0x4000 => "high",
        < 0x5000 => "system",
        _ => "protected",
    };

    /// <summary>Whether an integrity level is an administrator's, or
    /// null where it could not be read: high and above is where an
    /// elevated desktop program lives.</summary>
    public static bool? AdminFromIntegrity(uint? rid) =>
        rid is { } level ? level >= 0x3000 : null;
}
