namespace RayedDeck.Core;

/// <summary>One top-level window as Windows described it: whether its
/// styles say visible, the Desktop Window Manager's cloak reason (0
/// for none, and 0 where DWM would not answer, which proves no
/// cloak), its extended styles, whether another window owns it, and
/// its class. No handle, title or process travels with this: the
/// question is only whether a person could see this window in the
/// taskbar.</summary>
public sealed record WindowFacts(
    bool Visible, uint Cloaked, uint ExtendedStyle, bool HasOwner, string Class);

/// <summary>
/// Whether a window is really open in front of a person.
///
/// This is the v0.7.7 Settings bug, named. A Store or system app's
/// process lingers suspended after its window goes, so Settings,
/// Calculator and Notepad were already judged by their window alone —
/// but the window test was IsWindowVisible, which asks only whether
/// the WS_VISIBLE styles are set. The shell <i>cloaks</i> a suspended
/// app's ApplicationFrameWindow instead of hiding it: every style
/// still says visible, its rectangle is still on a monitor, and
/// nothing is presented to the user (Microsoft's own "How can I
/// detect that my window has been suppressed from the screen by the
/// shell?" is exactly this, and its answer is IsWindowVisible and
/// not DWMWA_CLOAKED). So a Settings frame closed days ago lit the
/// tile for ever, and a tap asked that ghost to close.
///
/// A real window here is therefore three things together: visible,
/// uncloaked, and taskbar-eligible by the shell's documented rules —
/// WS_EX_APPWINDOW forces a taskbar button, and without it an
/// unowned window gets one unless it is a tool window or a
/// no-activate one. The shell's own taskbar and desktop are never an
/// app's window, whatever process they belong to. A minimised window
/// passes, as it should: it is open in the taskbar. One honest
/// limit: a window on another virtual desktop is shell-cloaked from
/// here, so it reads as not open on this desktop, and a tap opens
/// the app as Windows itself answers that.
///
/// The same answer lights a window-only tile and chooses the windows
/// its tap may ask to close, so highlight and tap can never mean two
/// different windows.
/// </summary>
public static class WindowEligibility
{
    public const uint ToolWindow = 0x00000080; // WS_EX_TOOLWINDOW
    public const uint AppWindow = 0x00040000; // WS_EX_APPWINDOW
    public const uint NoActivate = 0x08000000; // WS_EX_NOACTIVATE

    /// <summary>Visible and presented: what any app's close may ask,
    /// dialog or main window alike. A cloaked ghost is asked nothing.</summary>
    public static bool IsPresented(WindowFacts window) =>
        window.Visible
        && window.Cloaked == 0
        && window.Class is not ("Shell_TrayWnd" or "Progman" or "WorkerW");

    /// <summary>Presented, and a window the taskbar would carry: the
    /// only thing a window-only app's highlight may rest on.</summary>
    public static bool IsTaskbarWindow(WindowFacts window) =>
        IsPresented(window)
        && ((window.ExtendedStyle & AppWindow) != 0
            || (!window.HasOwner
                && (window.ExtendedStyle & ToolWindow) == 0
                && (window.ExtendedStyle & NoActivate) == 0));
}
