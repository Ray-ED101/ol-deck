using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>Thin P/Invoke surface: system times, memory, media keys, one
/// command chord, lock, sleep and display power. Fixed calls only;
/// nothing here takes a shell command, a path or a caller-chosen
/// message, and the chord it presses is one Core built from its bounded
/// key list.</summary>
internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
        public readonly ulong ToUInt64() => ((ulong)High << 32) | Low;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    /// <summary>Idle/kernel/user ticks since boot. Kernel includes idle.</summary>
    public static bool TryGetSystemTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        if (GetSystemTimes(out var i, out var k, out var u))
        {
            (idle, kernel, user) = (i.ToUInt64(), k.ToUInt64(), u.ToUInt64());
            return true;
        }

        (idle, kernel, user) = (0, 0, 0);
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    public static bool TryGetMemory(out long totalBytes, out long usedBytes)
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref status))
        {
            totalBytes = (long)status.TotalPhys;
            usedBytes = (long)(status.TotalPhys - status.AvailPhys);
            return true;
        }

        (totalBytes, usedBytes) = (0, 0);
        return false;
    }

    [LibraryImport("user32.dll")]
    private static partial void keybd_event(byte virtualKey, byte scanCode, uint flags, nuint extraInfo);

    private const uint KeyEventKeyUp = 0x0002;
    public const byte VkMediaNextTrack = 0xB0;
    public const byte VkMediaPrevTrack = 0xB1;
    public const byte VkMediaPlayPause = 0xB3;

    /// <summary>Presses and releases one fixed media key.</summary>
    public static void PressMediaKey(byte virtualKey)
    {
        keybd_event(virtualKey, 0, 0, 0);
        keybd_event(virtualKey, 0, KeyEventKeyUp, 0);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool LockWorkStation();

    // INPUT and its union, whole: SendInput checks the size it is handed,
    // so the mouse and hardware shapes are here for their size alone and
    // are never filled in.
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HardwareInput
    {
        public uint Message;
        public ushort Low;
        public ushort High;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public HardwareInput Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, Input[] inputs, int size);

    private const uint InputKeyboard = 1;
    private const uint KeyEventExtended = 0x0001;

    private static bool Send(IReadOnlyList<HotkeyEvent> events)
    {
        var inputs = events.Select(e => new Input
        {
            Type = InputKeyboard,
            Union = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = (ushort)e.VirtualKey,
                    Flags = (e.Extended ? KeyEventExtended : 0)
                        | (e.KeyUp ? KeyEventKeyUp : 0),
                },
            },
        }).ToArray();
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>())
            == inputs.Length;
    }

    /// <summary>
    /// Presses one command chord and lets it go. The sequence is Core's
    /// — modifiers down, the key, every release in reverse, extended
    /// flags on the keys Windows calls extended — held for a moment in
    /// between, because some of Windows' own shortcuts miss a chord that
    /// is up again in the same instant. Whatever the press did, the
    /// whole release is always sent, so a partial failure cannot leave a
    /// modifier stuck down on the person's keyboard.
    ///
    /// False is Windows refusing the input: an administrator program in
    /// front is the usual reason, since an ordinary program may not send
    /// keys to an elevated one, and the lock screen is the other. True
    /// means the keys were sent and nothing more — whether Game Bar was
    /// enabled or the program in front acted is not something this call
    /// can know, so it is never claimed.
    /// </summary>
    public static bool TrySendChord(HotkeyModifiers modifiers, string keyId)
    {
        var (press, release) = CommandRules.Sequence(modifiers, keyId);
        var pressed = false;
        try
        {
            pressed = Send(press);
            if (pressed)
            {
                Thread.Sleep(45);
            }
        }
        finally
        {
            // Even a press Windows took only part of gets every release.
            pressed = Send(release) && pressed;
        }

        return pressed;
    }

    /// <summary>SYSTEM_POWER_CAPABILITIES, only the sleep flags, at their
    /// documented offsets in a buffer comfortably larger than the whole
    /// structure. Every field before them is one byte (BOOLEAN or BYTE,
    /// including a four-byte spare), which is what makes the offsets
    /// plain counts.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    private struct PowerCapabilities
    {
        [FieldOffset(3)] public byte SystemS1;
        [FieldOffset(4)] public byte SystemS2;
        [FieldOffset(5)] public byte SystemS3;
        [FieldOffset(25)] public byte AoAc;
    }

    // powrprof speaks BOOLEAN, one byte, not the four-byte BOOL above.
    [LibraryImport("powrprof.dll", SetLastError = true)]
    private static partial byte GetPwrCapabilities(out PowerCapabilities capabilities);

    [LibraryImport("powrprof.dll", SetLastError = true)]
    private static partial byte SetSuspendState(byte hibernate, byte force, byte wakeupEventsDisabled);

    /// <summary>Whether this PC offers sleep at all, so the panel can say
    /// so up front instead of offering a button that only fails. The
    /// capabilities are asked directly rather than through
    /// IsPwrSuspendAllowed, which only knows S1-S3 and would call a
    /// Modern Standby (S0 low power idle) machine sleepless.</summary>
    public static bool SuspendAllowed()
    {
        try
        {
            return GetPwrCapabilities(out var capabilities) != 0
                && (capabilities.SystemS1 != 0 || capabilities.SystemS2 != 0
                    || capabilities.SystemS3 != 0 || capabilities.AoAc != 0);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Sleeps the PC: suspend, never hibernate, never forced, and
    /// wake events left enabled. On success this only returns once the
    /// machine wakes again, so the phone sees the agent go away and finds
    /// it again on wake; false means Windows refused and nothing
    /// happened. There is no shutdown or restart anywhere in the agent.</summary>
    public static bool TrySleep()
    {
        // SetSuspendState needs SE_SHUTDOWN_NAME enabled. A signed-in
        // user holds that privilege but it starts disabled, so it is
        // turned on for this call and off again afterwards, rather than
        // left enabled in a program that listens on the network.
        if (!OpenProcessToken(GetCurrentProcess(), 0x0020 | 0x0008, out var token))
        {
            return false; // TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY
        }

        try
        {
            if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out var luid)
                || !SetShutdownPrivilege(token, luid, enabled: true))
            {
                return false;
            }

            try
            {
                return SetSuspendState(0, 0, 0) != 0;
            }
            finally
            {
                _ = SetShutdownPrivilege(token, luid, enabled: false);
            }
        }
        finally
        {
            _ = CloseHandle(token);
        }
    }

    private static bool SetShutdownPrivilege(IntPtr token, Luid luid, bool enabled)
    {
        var privileges = new TokenPrivileges
        {
            Count = 1,
            Luid = luid,
            Attributes = enabled ? 0x0002u : 0u, // SE_PRIVILEGE_ENABLED
        };
        // AdjustTokenPrivileges can return true without having assigned
        // everything; the last error is the part that tells the truth.
        return AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero)
            && Marshal.GetLastWin32Error() == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint Low;
        public int High;
    }

    /// <summary>TOKEN_PRIVILEGES with its one LUID_AND_ATTRIBUTES.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint Count;
        public Luid Luid;
        public uint Attributes;
    }

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW",
        StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValue(string? system, string name, out Luid luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustTokenPrivileges(
        IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool disableAll,
        ref TokenPrivileges newState, uint bufferLength,
        IntPtr previousState, IntPtr returnLength);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW", SetLastError = true)]
    private static partial IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    /// <summary>Turns the displays off without sleeping the PC:
    /// WM_SYSCOMMAND / SC_MONITORPOWER / 2, broadcast. The agent keeps
    /// running, and any input at the PC — mouse, keyboard — wakes the
    /// screens again. A broadcast has no meaningful return value, so
    /// there is no success to report beyond having asked.</summary>
    public static void TurnDisplayOff() =>
        _ = SendMessage(
            new IntPtr(0xFFFF), // HWND_BROADCAST
            0x0112, // WM_SYSCOMMAND
            new IntPtr(0xF170), // SC_MONITORPOWER
            new IntPtr(2)); // display off
}
