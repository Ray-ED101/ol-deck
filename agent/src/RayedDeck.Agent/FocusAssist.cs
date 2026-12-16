using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Focus assist, through the shell's own quiet-hours settings.
///
/// Microsoft documents no setter for this switch. The route tools that
/// really move it converge on is the undocumented per-user
/// QuietHoursSettings COM server — the effective profile read, the
/// person's own selection set, an active automatic moment cleared
/// once where one is still holding the PC quiet after an explicit tap
/// off — and that is the whole of what happens here, with Core's
/// profile rules deciding what any of it means. No CloudStore blob is
/// edited behind the shell's back, no notification-state write spoofs
/// a full-screen trigger, and the global toasts switch is not passed
/// off as Focus assist.
///
/// Undocumented is said plainly: every HRESULT is checked, a server
/// or a profile this does not recognise is unavailable, and success
/// is only the effective profile read back as the exact mode the
/// cycle asked for — Off, Priority only, Alarms only, Off.
/// Strings the server hands over are read and freed as COM strings.
/// </summary>
internal static class FocusAssist
{
    public static ToggleReading State() =>
        WithSettings(settings => ReadActive(settings) is { } reading
            ? reading
            : Unavailable("com-unavailable"))
        ?? Unavailable("com-unavailable");

    public static ControlOutcome Toggle() =>
        WithSettings(ToggleNow)
        ?? new ControlOutcome(new WindowsControlResponse(false,
            "Windows would not answer for Focus assist just now.", null),
            "com-unavailable");

    private static ToggleReading Unavailable(string diagnostic) =>
        new(false, null, "Unavailable", diagnostic);

    private static ControlOutcome ToggleNow(IQuietHoursSettings settings)
    {
        var current = Text(settings.GetActiveProfile);
        if (FocusAssistRules.NextProfile(current) is not { } target)
        {
            return new ControlOutcome(new WindowsControlResponse(false,
                "Windows would not say which Focus assist mode is on, so the tile "
                + "does not guess.", null), "unknown-profile");
        }

        if (settings.PutUserSelectedProfile(target) < 0)
        {
            return new ControlOutcome(new WindowsControlResponse(false,
                "Windows would not change Focus assist.",
                ReadActive(settings)?.Active), "set-failed");
        }

        var after = Text(settings.GetActiveProfile);
        if (target == FocusAssistRules.Unrestricted
            && FocusAssistRules.IsRestricted(after)
            && MomentIsRestricted(settings))
        {
            // The cycle just landed on off and an automatic rule's
            // current moment is what is still holding the PC quiet.
            // That moment goes, once; the rule itself is never
            // deleted or disabled, and no other tap touches one.
            ClearMoment(settings);
            after = Text(settings.GetActiveProfile);
        }

        var reading = after is null ? null : FocusAssistRules.Evaluate(after);
        return after == target
            ? new ControlOutcome(new WindowsControlResponse(true,
                $"Focus assist {FocusAssistRules.ModeName(target)}.", reading?.Active))
            : new ControlOutcome(new WindowsControlResponse(false,
                target == FocusAssistRules.Unrestricted
                    ? "Focus assist is still on. An automatic rule may be holding "
                      + "this PC quiet."
                    : "Windows did not show that Focus assist mode afterwards, so "
                      + "the tile does not claim it.",
                reading?.Active),
                target == FocusAssistRules.Unrestricted
                    ? "automatic-rule-active"
                    : "readback-mismatch");
    }

    private static ToggleReading? ReadActive(IQuietHoursSettings settings) =>
        Text(settings.GetActiveProfile) is { } profile
            ? FocusAssistRules.Evaluate(profile)
            : null;

    private static bool MomentIsRestricted(IQuietHoursSettings settings) =>
        FocusAssistRules.IsRestricted(Text(settings.GetActiveQuietMomentProfile));

    private static void ClearMoment(IQuietHoursSettings settings)
    {
        if (settings.GetQuietMomentsManager(out var pointer) < 0 || pointer == IntPtr.Zero)
        {
            return;
        }

        object? manager = null;
        try
        {
            manager = Marshal.GetObjectForIUnknown(pointer);
            _ = ((IQuietMomentsManager)manager).TurnOffCurrentlyActiveQuietMoment();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // The readback after this is the answer either way.
        }
        finally
        {
            AudioVolume.Release(manager);
            _ = Marshal.Release(pointer);
        }
    }

    /// <summary>One profile string the server handed over, read and
    /// freed as the COM string it is, or null where the call refused.</summary>
    private static string? Text(GetProfile get)
    {
        if (get(out var pointer) < 0 || pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    private delegate int GetProfile(out IntPtr profile);

    private static T? WithSettings<T>(Func<IQuietHoursSettings, T?> work)
        where T : class
    {
        var clsid = new Guid("F53321FA-34F8-4B7F-B9A3-361877CB94CF");
        var iid = new Guid("6BFF4732-81EC-4FFB-AE67-B6C1BC29631F");
        if (CoCreateInstance(ref clsid, IntPtr.Zero, 4 /* CLSCTX_LOCAL_SERVER */,
                ref iid, out var pointer) < 0
            || pointer == IntPtr.Zero)
        {
            return null;
        }

        object? settings = null;
        try
        {
            settings = Marshal.GetObjectForIUnknown(pointer);
            return work((IQuietHoursSettings)settings);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or PlatformNotSupportedException)
        {
            return null;
        }
        finally
        {
            AudioVolume.Release(settings);
            _ = Marshal.Release(pointer);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        ref Guid clsid, IntPtr outer, uint context, ref Guid iid, out IntPtr instance);
}

// The quiet-hours interfaces in exact vtable order; the members this
// agent never calls keep placeholder signatures so the slots line up,
// and every member it does call returns its HRESULT to be checked.

[ComImport]
[Guid("6BFF4732-81EC-4FFB-AE67-B6C1BC29631F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IQuietHoursSettings
{
    [PreserveSig] int GetUserSelectedProfile(out IntPtr profile);
    [PreserveSig] int PutUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] string profile);
    [PreserveSig] int GetProfile([MarshalAs(UnmanagedType.LPWStr)] string profile, out IntPtr result);
    [PreserveSig] int GetAllProfileData(out uint count, out IntPtr data);
    [PreserveSig] int GetDisplayNameForProfile([MarshalAs(UnmanagedType.LPWStr)] string profile, out IntPtr name);
    [PreserveSig] int GetQuietMomentsManager(out IntPtr manager);
    [PreserveSig] int GetOffProfileId(out IntPtr profile);
    [PreserveSig] int GetActiveQuietMomentProfile(out IntPtr profile);
    [PreserveSig] int PutActiveQuietMomentProfile([MarshalAs(UnmanagedType.LPWStr)] string profile);
    [PreserveSig] int GetActiveProfile(out IntPtr profile);
    [PreserveSig] int GetQuietHoursPinnedContactManager(out IntPtr manager);
    [PreserveSig] int QuietMomentsShowSummaryEnabled(out int enabled);
    [PreserveSig] int GetAlwaysAllowedApps(out uint count, out IntPtr apps);
    [PreserveSig] int StartProcessing();
    [PreserveSig] int StopProcessing();
}

[ComImport]
[Guid("B0217783-87B7-422C-B902-5C148C14F150")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IQuietMomentsManager
{
    [PreserveSig] int GetAllQuietMomentModes(out uint count, out IntPtr modes);
    [PreserveSig] int GetQuietMoment(uint id, out IntPtr moment);
    [PreserveSig] int TurnOffCurrentlyActiveQuietMoment();
    [PreserveSig] int GetActiveQuietMoment(out uint id);
}
