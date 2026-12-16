using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Bringing a window a tile just opened to the front, in the order
/// Windows itself allows.
///
/// First the documented route whole: a minimised window restored to
/// its own size and place (and only a minimised one), then
/// SetForegroundWindow, and the foreground read back — the call's
/// return value alone has lied to too many programs. That is enough
/// where the agent holds foreground rights, where nothing is in
/// front, or where the lock has expired, and a launched process
/// whose id is known is handed whatever rights the agent really has
/// through AllowSetForegroundWindow for that process alone, never
/// ASFW_ANY: rights the agent does not hold cannot be given, and
/// rights for every process on the PC are not this tile's to grant.
///
/// A tray agent answering a phone usually holds none, and plain
/// SetForegroundWindow then only flashes the taskbar button — the
/// reported bug. The second attempt is the documented
/// AttachThreadInput, narrowly: this thread's input state shared
/// with the foreground thread's for the two calls that need it and
/// detached in a finally, so the window manager judges the request
/// from the queue that is in front. Microsoft's warning about it is
/// honoured rather than waved away — attaching to a thread that is
/// not processing messages can hang the caller, so Core refuses the
/// attempt where the foreground window or the target is hung, where
/// there is no foreground thread, or where it is this one; no other
/// thread is ever attached, and nothing stays attached past the
/// attempt. SwitchToThisWindow is undocumented and not used. No
/// topmost toggle, no resize or maximise, no synthetic Alt key into
/// whatever the person is typing in, and no foreground-lock system
/// setting read or written.
///
/// What can still refuse, said plainly: a window running with
/// administrator rights may not take a restore or an activation from
/// this unelevated agent (UIPI), a full-screen game or an active menu
/// may keep the foreground, and a program that opens only a tray icon
/// or takes longer than the bounded wait to show a window has nothing
/// to bring forward yet. Each ends in a fixed diagnostic word and the
/// app stays opened; nothing is forced and no success is claimed the
/// foreground did not read back.
/// </summary>
internal static class WindowActivator
{
    /// <summary>Hand one just-started process whatever foreground
    /// rights this agent really holds. A refusal is ordinary — a tray
    /// agent usually holds none — and the activation after the launch
    /// is the real attempt either way.</summary>
    public static void AllowForeground(int processId)
    {
        if (processId > 0)
        {
            _ = AllowSetForegroundWindow((uint)processId);
        }
    }

    /// <summary>One window asked to come forward. The word returned is
    /// a fixed diagnostic: already-foreground, foreground,
    /// attached-foreground, hung-window, or refused.</summary>
    public static string Activate(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindow(window))
        {
            return "refused";
        }

        if (IsForeground(window) && !IsIconic(window))
        {
            return "already-foreground";
        }

        Restore(window);
        _ = BringWindowToTop(window);
        _ = SetForegroundWindow(window);
        if (IsForeground(window))
        {
            return "foreground";
        }

        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero
            ? 0
            : GetWindowThreadProcessId(foreground, out _);
        var currentThread = GetCurrentThreadId();
        if (!WindowActivationRules.MayAttachInput(
                currentThread, foregroundThread,
                foreground != IntPtr.Zero && IsHungAppWindow(foreground),
                IsHungAppWindow(window)))
        {
            return IsHungAppWindow(window)
                    || (foreground != IntPtr.Zero && IsHungAppWindow(foreground))
                ? "hung-window"
                : "refused";
        }

        // This thread has called USER functions above, so it has the
        // message queue attaching requires. Attached for the restore
        // and the foreground call alone, detached whatever happens.
        if (!AttachThreadInput(currentThread, foregroundThread, true))
        {
            return "refused";
        }

        try
        {
            Restore(window);
            _ = BringWindowToTop(window);
            _ = SetForegroundWindow(window);
        }
        finally
        {
            _ = AttachThreadInput(currentThread, foregroundThread, false);
        }

        return IsForeground(window) ? "attached-foreground" : "refused";
    }

    private static void Restore(IntPtr window)
    {
        if (WindowActivationRules.ShouldRestore(IsIconic(window)))
        {
            // Async, so a busy program's queue cannot hold this
            // thread, and SW_RESTORE alone: the window's own size
            // and place, never a maximise.
            _ = ShowWindowAsync(window, 9 /* SW_RESTORE */);
        }
    }

    private static bool IsForeground(IntPtr window)
    {
        var foreground = GetForegroundWindow();
        return foreground != IntPtr.Zero
            && (foreground == window
                || GetAncestor(foreground, 2 /* GA_ROOT */) == window);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(
        uint attach, uint attachTo, [MarshalAs(UnmanagedType.Bool)] bool attachInput);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsHungAppWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr window, int command);
}
