namespace RayedDeck.Core;

/// <summary>What Windows calls a connection. <see cref="Unknown"/> is a
/// real answer — the Network List Manager was unavailable, or the
/// adapter has no connection it knows — and is never shown as a warning,
/// because guessing "Public" would cry wolf on a working setup.</summary>
public enum NetworkCategory
{
    Unknown,
    Public,
    Private,
    Domain,
}

/// <summary>One adapter's connection category, as the Windows half read
/// it. The adapter id is the interface GUID both the address list and
/// the Network List Manager name adapters by.</summary>
public sealed record AdapterNetworkCategory(string AdapterId, NetworkCategory Category);

/// <summary>
/// Which category the connection the phone is told to use is in.
///
/// This exists because of a real failure: the PC's Ethernet was set to
/// Public, Windows Firewall quite correctly blocked the phone, and
/// nothing on screen said so. The category has to be the primary
/// adapter's own — a VPN or a virtual switch sitting on Public beside a
/// Private home connection is not a problem to warn about — so readings
/// are matched by adapter id, and only that adapter's answer counts.
/// Pure logic, kept out of the COM reading so it can be tested anywhere.
/// </summary>
public static class NetworkCategories
{
    /// <summary>NLM_NETWORK_CATEGORY as Windows numbers it: public,
    /// private, domain authenticated. Anything else is not a category
    /// this agent knows, and reads as unknown rather than a guess.</summary>
    public static NetworkCategory FromWindowsCategory(int category) => category switch
    {
        0 => NetworkCategory.Public,
        1 => NetworkCategory.Private,
        2 => NetworkCategory.Domain,
        _ => NetworkCategory.Unknown,
    };

    /// <summary>
    /// The category of one adapter among the readings. Ids are compared
    /// as the GUIDs they are, so braces and case — the address list and
    /// the Network List Manager do not spell them alike — never lose a
    /// match. An adapter can carry more than one connection; if they
    /// disagree, Public wins, because the firewall profile that blocks
    /// the phone is the one worth saying out loud, and a known category
    /// always beats an unknown one.
    /// </summary>
    public static NetworkCategory ForAdapter(
        string? adapterId, IReadOnlyList<AdapterNetworkCategory> readings)
    {
        if (!Guid.TryParse(adapterId, out var wanted))
        {
            return NetworkCategory.Unknown;
        }

        var categories = readings
            .Where(r => Guid.TryParse(r.AdapterId, out var id) && id == wanted)
            .Select(r => r.Category)
            .ToList();
        if (categories.Contains(NetworkCategory.Public))
        {
            return NetworkCategory.Public;
        }

        return categories.FirstOrDefault(c => c != NetworkCategory.Unknown);
    }
}
