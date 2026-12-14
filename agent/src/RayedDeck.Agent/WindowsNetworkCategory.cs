using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Each connected adapter's network category, read from the Windows
/// Network List Manager — the same Public/Private answer Windows
/// Settings shows and the firewall acts on. Read only, always: the
/// agent warns about a Public home connection and opens Settings, and
/// never changes the category itself, because deciding a network is
/// trusted is the PC owner's call, not a desk panel's.
///
/// Connections are enumerated rather than networks, because a connection
/// names the adapter it is on, and only the adapter the phone is told to
/// use matters (see Core's <see cref="NetworkCategories"/>). Every
/// failure — NLM unavailable, a COM error, an adapter vanishing
/// mid-read — degrades to no reading, which the window shows as no
/// warning rather than a guessed one.
/// </summary>
internal static class WindowsNetworkCategory
{
    public static IReadOnlyList<AdapterNetworkCategory> Read()
    {
        object? managerObject = null;
        IEnumNetworkConnections? connections = null;
        try
        {
            var clsid = new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"); // NetworkListManager
            var type = Type.GetTypeFromCLSID(clsid)
                ?? throw new COMException("NetworkListManager missing.");
            managerObject = Activator.CreateInstance(type);
            var manager = (INetworkListManager)managerObject!;
            if (manager.GetNetworkConnections(out connections) != 0 || connections is null)
            {
                return [];
            }

            var readings = new List<AdapterNetworkCategory>();
            // One connection at a time, and a bound besides: a PC has a
            // handful of connections, and an enumerator that never ends
            // must not hold the window.
            for (var taken = 0; taken < 64; taken++)
            {
                if (connections.Next(1, out var pointer, out var fetched) != 0
                    || fetched == 0 || pointer == IntPtr.Zero)
                {
                    break;
                }

                object? connectionObject = null;
                try
                {
                    connectionObject = Marshal.GetObjectForIUnknown(pointer);
                    if (Reading((INetworkConnection)connectionObject) is { } reading)
                    {
                        readings.Add(reading);
                    }
                }
                finally
                {
                    Release(connectionObject);
                    _ = Marshal.Release(pointer);
                }
            }

            return readings;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or PlatformNotSupportedException)
        {
            return [];
        }
        finally
        {
            Release(connections);
            Release(managerObject);
        }
    }

    /// <summary>One connected connection's adapter and its network's
    /// category, or null when Windows will not say. Disconnected
    /// connections are left out: an old Public profile on this adapter
    /// must not warn about the Private network it is on now.</summary>
    private static AdapterNetworkCategory? Reading(INetworkConnection connection)
    {
        INetwork? network = null;
        try
        {
            // VARIANT_BOOL: -1 is true, 0 is false.
            if (connection.GetIsConnected(out var connected) != 0 || connected == 0
                || connection.GetAdapterId(out var adapterId) != 0
                || connection.GetNetwork(out network) != 0 || network is null
                || network.GetCategory(out var category) != 0)
            {
                return null;
            }

            return new AdapterNetworkCategory(
                adapterId.ToString(), NetworkCategories.FromWindowsCategory(category));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            Release(network);
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.FinalReleaseComObject(comObject);
        }
    }
}

// The Network List Manager interfaces, in exact vtable order after
// IDispatch; unused members keep placeholder signatures so the slots line
// up. All four are dual interfaces in netlistmgr.h, and only the reading
// members are ever called — SetCategory exists in the vtable and is
// deliberately never used.

[ComImport]
[Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetworkListManager
{
    [PreserveSig] int GetNetworks(int flags, out IntPtr networks);
    [PreserveSig] int GetNetwork(Guid networkId, out INetwork network);
    [PreserveSig] int GetNetworkConnections(out IEnumNetworkConnections connections);
    [PreserveSig] int GetNetworkConnection(Guid connectionId, out INetworkConnection connection);
    [PreserveSig] int GetIsConnectedToInternet(out short connected); // VARIANT_BOOL
    [PreserveSig] int GetIsConnected(out short connected);
    [PreserveSig] int GetConnectivity(out int connectivity);
}

[ComImport]
[Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IEnumNetworkConnections
{
    [PreserveSig] int NewEnum(out IntPtr enumerator);

    /// <summary>Asked for one connection at a time, so the array the
    /// native signature names is a single interface pointer, released by
    /// the caller.</summary>
    [PreserveSig] int Next(uint count, out IntPtr connection, out uint fetched);
    [PreserveSig] int Skip(uint count);
    [PreserveSig] int Reset();
    [PreserveSig] int Clone(out IEnumNetworkConnections connections);
}

[ComImport]
[Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetworkConnection
{
    [PreserveSig] int GetNetwork(out INetwork network);
    [PreserveSig] int GetIsConnectedToInternet(out short connected); // VARIANT_BOOL
    [PreserveSig] int GetIsConnected(out short connected);
    [PreserveSig] int GetConnectivity(out int connectivity);
    [PreserveSig] int GetConnectionId(out Guid connectionId);
    [PreserveSig] int GetAdapterId(out Guid adapterId);
    [PreserveSig] int GetDomainType(out int domainType);
}

[ComImport]
[Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetwork
{
    [PreserveSig] int GetName([MarshalAs(UnmanagedType.BStr)] out string name);
    [PreserveSig] int SetName([MarshalAs(UnmanagedType.BStr)] string name);
    [PreserveSig] int GetDescription([MarshalAs(UnmanagedType.BStr)] out string description);
    [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.BStr)] string description);
    [PreserveSig] int GetNetworkId(out Guid networkId);
    [PreserveSig] int GetDomainType(out int domainType);
    [PreserveSig] int GetNetworkConnections(out IEnumNetworkConnections connections);
    [PreserveSig]
    int GetTimeCreatedAndConnected(
        out uint createdLow, out uint createdHigh, out uint connectedLow, out uint connectedHigh);
    [PreserveSig] int GetIsConnectedToInternet(out short connected); // VARIANT_BOOL
    [PreserveSig] int GetIsConnected(out short connected);
    [PreserveSig] int GetConnectivity(out int connectivity);
    [PreserveSig] int GetCategory(out int category);
    [PreserveSig] int SetCategory(int category);
}
