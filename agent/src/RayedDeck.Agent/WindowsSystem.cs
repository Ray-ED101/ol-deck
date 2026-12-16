using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>Point-in-time machine facts that do not need sampling history.</summary>
internal static class WindowsSystem
{
    private static readonly Lazy<string?> ProcessorName = new(ReadCpuName);

    /// <summary>The processor's real name as Windows names it, read
    /// once — a processor does not change while the agent runs — from
    /// the registry's own processor description and cleaned in Core.
    /// Null where Windows gives no name or will not be read, which
    /// costs this field alone.</summary>
    public static string? CpuName() => ProcessorName.Value;

    private static string? ReadCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return HardwareNames.CleanCpuName(
                key?.GetValue("ProcessorNameString") as string);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or System.Security.SecurityException)
        {
            return null;
        }
    }

    public static MemoryState Memory() =>
        Native.TryGetMemory(out var total, out var used)
            ? new MemoryState(total, used)
            : new MemoryState(0, 0);

    /// <summary>The fixed drives, asked on every poll as v0.7.0 asked
    /// them (v0.7.1 cached them for ten seconds to save CPU; that cut
    /// is undone with the rest).</summary>
    public static IReadOnlyList<DiskState> Disks() => ReadDisks();

    private static IReadOnlyList<DiskState> ReadDisks()
    {
        var disks = new List<DiskState>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                disks.Add(new DiskState(
                    drive.Name.TrimEnd('\\'), // "C:\" -> "C:"
                    drive.VolumeLabel ?? string.Empty,
                    drive.TotalSize,
                    drive.AvailableFreeSpace));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // One unreadable drive should not blank the whole panel.
            }
        }

        return disks;
    }

    /// <summary>
    /// The addresses the phone can plausibly reach, with the real
    /// home-network one picked out: private IPv4s on adapters that are up,
    /// the adapter with a default gateway first (see Core's
    /// <see cref="NetworkAddresses"/> for the choice itself). Virtual
    /// adapters are reported too, labelled by name, just not promoted.
    /// </summary>
    public static SelectedAddresses LocalAddresses()
    {
        var addresses = new List<AdapterAddress>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            IPInterfaceProperties properties;
            try
            {
                properties = nic.GetIPProperties();
            }
            catch (NetworkInformationException)
            {
                continue; // Adapter vanished while we looked.
            }

            // A default gateway is what separates the connection to the
            // router from host-only virtual switches and bridges.
            var hasGateway = properties.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork &&
                !g.Address.Equals(IPAddress.Any));
            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    addresses.Add(new AdapterAddress(
                        nic.Name, unicast.Address.ToString(),
                        IsPrivate(unicast.Address), hasGateway,
                        // The interface GUID, so this adapter's own
                        // Public/Private category can be found later.
                        nic.Id));
                }
            }
        }

        return NetworkAddresses.Select(addresses);
    }

    private static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168);
    }
}
