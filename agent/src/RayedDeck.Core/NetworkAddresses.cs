namespace RayedDeck.Core;

/// <summary>One IPv4 address on one network adapter, with the two facts the
/// choice of "the address to type into the phone" depends on.
/// <see cref="AdapterId"/> is the interface GUID, carried so the chosen
/// adapter's own network category can be found (see
/// <see cref="NetworkCategories"/>); the choice itself never reads it.</summary>
public sealed record AdapterAddress(
    string AdapterName,
    string Address,
    bool IsPrivate,
    bool HasDefaultGateway,
    string? AdapterId = null);

/// <summary>The address to show prominently, plus the rest worth listing.</summary>
public sealed record SelectedAddresses(
    AdapterAddress? Primary,
    IReadOnlyList<AdapterAddress> Others);

/// <summary>
/// Picks which local address the agent window presents as the one to use.
/// A typical PC also has virtual adapters (hypervisors, VPNs, container
/// bridges) whose addresses the phone can never reach, so dumping every
/// address equally helps nobody. The real home-network adapter is the one
/// with a default gateway — that is the router the phone is on too — so a
/// private address with a gateway wins; the rest stay listed, labelled by
/// adapter, in case the guess is wrong. Pure logic, kept out of the Windows
/// adapter enumeration so it can be tested anywhere.
/// </summary>
public static class NetworkAddresses
{
    public static SelectedAddresses Select(IReadOnlyList<AdapterAddress> addresses)
    {
        // One entry per address. If two adapters somehow report the same
        // address, keep the more useful report (the one with a gateway).
        var distinct = new List<AdapterAddress>();
        foreach (var address in addresses)
        {
            var existing = distinct.FindIndex(a => a.Address == address.Address);
            if (existing < 0)
            {
                distinct.Add(address);
            }
            else if (address.HasDefaultGateway && !distinct[existing].HasDefaultGateway)
            {
                distinct[existing] = address;
            }
        }

        // The phone reaches this PC over the home network, so when any
        // private address exists the public ones are not candidates at all.
        var candidates = distinct.Any(a => a.IsPrivate)
            ? distinct.Where(a => a.IsPrivate).ToList()
            : distinct;

        var primary = candidates.FirstOrDefault(a => a.HasDefaultGateway)
            ?? candidates.FirstOrDefault();
        var others = candidates.Where(a => a != primary).ToList();
        return new SelectedAddresses(primary, others);
    }
}
