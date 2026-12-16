using System.Runtime.InteropServices;

namespace RayedDeck.Agent;

/// <summary>
/// The RAS structures and calls the VPN toggle uses, whole.
///
/// These are the current Windows SDK layouts, field for field, with
/// the packing the SDK gives them — the two structures carrying a
/// handle or a pointer are packed to four bytes, which is why a
/// hand-rolled guess would put every field after the handle in the
/// wrong place on a 64-bit PC. Nothing is truncated: RAS checks the
/// size it is handed, and an entry's properties arrive in a buffer
/// at least the whole structure, of which this agent reads the type
/// alone. The sizes are asserted in tests, which is layout proof and
/// not Windows runtime proof.
///
/// Only the fixed calls a configured Windows VPN needs are here:
/// enumerate entries and connections, read an entry's type and its
/// saved dial parameters, dial, hang up, and ask a connection's
/// status. No dialog API, no EAP user interface, no credential this
/// agent inspects: the saved password member carries a handle to what
/// Windows saved, never the password, and it goes from Windows back
/// to Windows unread.
/// </summary>
internal static class RasNative
{
    public const uint BufferTooSmall = 603;
    public const uint EntryAllUsers = 0x00000001;
    public const uint EntryTypeVpn = 2;
    public const uint StateConnected = 0x2000;
    public const uint StateDisconnected = 0x2001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct EntryName
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Entry;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 261)]
        public string PhonebookPath;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Luid
    {
        public uint Low;
        public int High;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    public struct Connection
    {
        public uint Size;
        public IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Entry;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)]
        public string DeviceType;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Phonebook;
        public uint SubEntry;
        public Guid EntryId;
        public uint Flags;
        public Luid Luid;
        public Guid CorrelationId;
    }

    /// <summary>A tunnel endpoint: its type and the sixteen bytes the
    /// larger of its two addresses needs. This agent reads neither —
    /// a server address is exactly what never reaches a tile or a log —
    /// so the bytes are here for their size alone.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TunnelEndpoint
    {
        public uint Type;
        public uint First;
        public uint Second;
        public uint Third;
        public uint Fourth;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ConnectionStatus
    {
        public uint Size;
        public uint State;
        public uint Error;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)]
        public string DeviceType;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)]
        public string PhoneNumber;
        public TunnelEndpoint Local;
        public TunnelEndpoint Remote;
        public uint SubState;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    public struct DialParams
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Entry;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)]
        public string PhoneNumber;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)]
        public string CallbackNumber;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string UserName;
        // A handle to the password Windows saved, where it saved one,
        // never the password itself; unread here either way.
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Password;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)]
        public string Domain;
        public uint SubEntry;
        public nuint CallbackId;
        public uint InterfaceIndex;
        public IntPtr EncryptedPassword;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IpAddress
    {
        public byte A;
        public byte B;
        public byte C;
        public byte D;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Ipv6Address
    {
        public uint First;
        public uint Second;
        public uint Third;
        public uint Fourth;
    }

    /// <summary>A phone-book entry whole, as the current SDK has it.
    /// The one field this agent reads is <see cref="Type"/>; the rest,
    /// a server name included, is here so the size RAS is handed is
    /// the real one and the type is where Windows put it.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Entry
    {
        public uint Size;
        public uint Options;
        public uint CountryId;
        public uint CountryCode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 11)]
        public string AreaCode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)]
        public string LocalPhoneNumber;
        public uint AlternateOffset;
        public IpAddress Address;
        public IpAddress Dns;
        public IpAddress DnsAlternate;
        public IpAddress Wins;
        public IpAddress WinsAlternate;
        public uint FrameSize;
        public uint NetProtocols;
        public uint FramingProtocol;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Script;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string AutodialDll;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string AutodialFunction;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)]
        public string DeviceType;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 33)]
        public string X25PadType;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 201)]
        public string X25Address;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 201)]
        public string X25Facilities;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 201)]
        public string X25UserData;
        public uint Channels;
        public uint Reserved1;
        public uint Reserved2;
        public uint SubEntries;
        public uint DialMode;
        public uint DialExtraPercent;
        public uint DialExtraSampleSeconds;
        public uint HangUpExtraPercent;
        public uint HangUpExtraSampleSeconds;
        public uint IdleDisconnectSeconds;
        public uint Type;
        public uint EncryptionType;
        public uint CustomAuthKey;
        public Guid Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string CustomDialDll;
        public uint VpnStrategy;
        public uint Options2;
        public uint Options3;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string DnsSuffix;
        public uint TcpWindowSize;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string PrerequisitePhonebook;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string PrerequisiteEntry;
        public uint RedialCount;
        public uint RedialPause;
        public Ipv6Address Ipv6Dns;
        public Ipv6Address Ipv6DnsAlternate;
        public uint Ipv4InterfaceMetric;
        public uint Ipv6InterfaceMetric;
        public Ipv6Address Ipv6;
        public uint Ipv6PrefixLength;
        public uint NetworkOutageTime;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Idi;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Idr;
        public int IsImsConfig;
        public uint IdiType;
        public uint IdrType;
        public int DisableIkev2Fragmentation;
    }

    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RasEnumEntriesW(
        string? reserved, string? phonebook, [In, Out] EntryName[] entries,
        ref uint size, out uint count);

    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RasEnumConnectionsW(
        [In, Out] Connection[] connections, ref uint size, out uint count);

    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RasGetEntryPropertiesW(
        string? phonebook, string entry, [In, Out] byte[]? buffer, ref uint size,
        IntPtr deviceInfo, IntPtr deviceInfoSize);

    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RasGetEntryDialParamsW(
        string? phonebook, ref DialParams parameters, out int passwordSaved);

    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RasDialW(
        IntPtr extensions, string? phonebook, ref DialParams parameters,
        uint notifyType, IntPtr notify, out IntPtr connection);

    [DllImport("rasapi32.dll")]
    public static extern uint RasHangUpW(IntPtr connection);

    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RasGetConnectStatusW(
        IntPtr connection, ref ConnectionStatus status);
}
