namespace RayedDeck.Core;

/// <summary>One real window an opened app could be brought to the
/// front by: its handle as a plain number (Core knows no Win32),
/// whether the taskbar would carry it, whether it was already there
/// before the launch, and its place in the enumeration, which is
/// Windows' own front-to-back order.</summary>
public sealed record ActivationCandidate(
    long Handle, bool TaskbarWindow, bool ExistedBeforeLaunch, int ZOrder);

/// <summary>
/// Which window a tile's launch should pop up, and what may be done
/// to it.
///
/// The v0.7.7 bug was not a window style: every launcher started the
/// program correctly — no hidden or minimised style anywhere — and
/// then walked away. The agent lives in the tray and a phone tap is
/// an HTTP request, not input Windows saw, so neither the agent nor
/// the program it started holds foreground rights while the person
/// is working in another window; Windows' foreground lock therefore
/// did exactly what Microsoft documents and flashed the taskbar
/// button instead of presenting the window. Task Manager in the
/// screenshot is that flash, not a Task Manager quirk.
///
/// Selection is deliberately plain. A taskbar window beats a dialog
/// or tool window, so a splash or a palette never speaks for the app
/// where a real window exists; among taskbar windows one that
/// appeared because of this launch beats one already there, so a
/// second Explorer folder or a newly uncloaked Settings frame is the
/// one shown; and inside one kind Windows' own front-to-back order
/// decides. An existing single-instance window is still chosen
/// where nothing new appeared, which is the open-only launch's case
/// and a launch Windows routed to the instance already running.
/// Nothing here can choose a cloaked ghost: the snapshot never
/// carries one.
///
/// The only window state activation may change is minimised, back to
/// the size and place the window already had. No maximise, no
/// resize, no topmost, and no system foreground-lock setting is
/// touched; a window the person arranged stays arranged.
/// </summary>
public static class WindowActivationRules
{
    public static ActivationCandidate? Select(
        IReadOnlyList<ActivationCandidate> candidates) =>
        candidates
            .OrderByDescending(candidate => candidate.TaskbarWindow)
            .ThenBy(candidate => candidate.ExistedBeforeLaunch)
            .ThenBy(candidate => candidate.ZOrder)
            .FirstOrDefault();

    /// <summary>Restore is for a minimised window alone; a window
    /// already at its own size is only asked to come forward.</summary>
    public static bool ShouldRestore(bool minimised) => minimised;

    /// <summary>Whether the attached-input attempt may be made at
    /// all: a real foreground thread, not this one, and neither the
    /// foreground window nor the target hung. Attaching input queues
    /// to a thread that is not processing messages is the hang
    /// Microsoft warns about, so a hung window is refused here
    /// rather than risked; the plain attempt has already been made
    /// by then, and the taskbar flash is the honest remainder.</summary>
    public static bool MayAttachInput(
        uint currentThread, uint foregroundThread,
        bool foregroundHung, bool targetHung) =>
        currentThread != 0
        && foregroundThread != 0
        && foregroundThread != currentThread
        && !foregroundHung
        && !targetHung;
}
