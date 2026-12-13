using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>Point-in-time machine facts that do not need sampling history.</summary>
internal static class WindowsSystem
{
    public static MemoryState Memory() =>
        Native.TryGetMemory(out var total, out var used)
            ? new MemoryState(total, used)
            : new MemoryState(0, 0);

    public static IReadOnlyList<DiskState> Disks()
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
    /// The addresses the phone can plausibly reach: private IPv4s on adapters
    /// that are up, falling back to any non-loopback IPv4.
    /// </summary>
    public static IReadOnlyList<string> LocalIPv4Addresses()
    {
        var all = new List<IPAddress>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            all.AddRange(nic.GetIPProperties().UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address));
        }

        var privates = all.Where(IsPrivate).ToList();
        return (privates.Count > 0 ? privates : all)
            .Select(a => a.ToString()).Distinct().ToList();
    }

    private static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168);
    }
}
