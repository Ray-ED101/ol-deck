using System.Runtime.InteropServices;

namespace RayedDeck.Agent;

/// <summary>Thin P/Invoke surface: system times, memory, media keys, lock.</summary>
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
}
