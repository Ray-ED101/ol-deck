using System.Security.Cryptography;
using System.Text.Json;

namespace RayedDeck.Core;

/// <summary>One program the person at the PC chose for the phone, as stored
/// on disk. <see cref="Id"/> is a stable opaque id (see
/// <see cref="CustomAppRules"/>); <see cref="ExecutablePath"/> exists only
/// in this local file and the agent's memory. It is never sent over the
/// protocol, logged, put in diagnostics, or quoted in an error message —
/// the phone receives the id and the label, and nothing else.</summary>
public sealed record CustomApp(string Id, string Label, string ExecutablePath);

/// <summary>Why adding a custom app did or did not work, so the window can
/// say the true thing without ever quoting the path back.</summary>
public enum CustomAppAddResult
{
    Added,
    InvalidPath,
    InvalidLabel,
    Duplicate,
    Full,
    StoreUnavailable,
}

/// <summary>What an id from the phone turned out to name. The server maps
/// these straight onto the protocol: a malformed id is a 400 before any
/// lookup, a well-shaped id nobody registered (or that was removed) is a
/// 404, and only a found app is ever launched.</summary>
public enum CustomAppLookupStatus
{
    MalformedId,
    Unknown,
    Found,
}

public sealed record CustomAppLookup(CustomAppLookupStatus Status, CustomApp? App);

/// <summary>
/// The rules for PC-chosen custom apps, kept platform-free so they can be
/// tested anywhere.
///
/// This is the one place the fixed action allowlist grows, and it grows
/// only at the PC: the person sitting at the machine picks a program in
/// the agent window, and the phone can later name nothing but the opaque
/// id the agent issued for it. There are no arguments, no scripts, no
/// shortcuts, no shell, no URLs and no phone-supplied paths anywhere in
/// this — a stolen LAN token can open the apps the PC's owner already
/// chose, and cannot turn into remote code execution.
/// </summary>
public static class CustomAppRules
{
    /// <summary>How many hex characters an id has: 128 random bits, the
    /// same shape as a media session id.</summary>
    public const int IdLength = 32;

    /// <summary>Enough tiles for any desk panel, and a bound a hand-edited
    /// store or a stuck file picker cannot grow past.</summary>
    public const int MaxApps = 24;

    /// <summary>A tile label, not a description.</summary>
    public const int MaxLabelLength = 40;

    /// <summary>A fresh opaque id: 32 lowercase hex characters of
    /// cryptographic randomness, derived from nothing about the program,
    /// so an id reveals neither its path nor its name.</summary>
    public static string NewId() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(IdLength / 2));

    /// <summary>An id is exactly <see cref="IdLength"/> lowercase hex
    /// characters, the shape <see cref="NewId"/> produces. Anything else
    /// was never issued here, including an uppercase spelling of a real
    /// id or a path dressed up as one.</summary>
    public static bool IsValidId(string? id) =>
        id is { Length: IdLength } && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>
    /// Whether a string is shaped like the program file the PC's file
    /// picker may hand over: a <c>.exe</c> with something before the
    /// extension, no quotes or control characters, and not a URL. This is
    /// the shape only; whether the file is actually there, and is a file
    /// rather than a directory, is checked against the real disk when an
    /// app is added and again when it is launched, because programs get
    /// uninstalled. Scripts, batch files, PowerShell, shortcuts and
    /// everything else fail here by extension alone.
    /// </summary>
    public static bool IsExecutablePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || path.Contains('"')
            || path.Any(char.IsControl)
            || path.Contains("://", StringComparison.Ordinal)
            || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Something has to be named before the extension: "C:\.exe" and a
        // bare ".exe" are not programs. Both separators count, because
        // this check is platform-free and Windows accepts either.
        var stem = path[..^".exe".Length];
        var lastSeparator = stem.LastIndexOfAny(['\\', '/']);
        return stem[(lastSeparator + 1)..].Trim().Length > 0;
    }

    /// <summary>The label a typed name becomes, cleaned the way every name
    /// some other program supplied is cleaned (see
    /// <see cref="Validation.CleanDisplayName"/>), or null when nothing
    /// printable remains, so a tile is never blank.</summary>
    public static string? CleanLabel(string? label) =>
        Validation.CleanDisplayName(label, MaxLabelLength);

    /// <summary>
    /// The label the add dialog starts with. The file's own description
    /// first ("OBS Studio", "Notepad"), because a product name is often
    /// the suite rather than the program ("Microsoft Windows Operating
    /// System" for half of System32); then the product name; then the
    /// file name without its extension, with underscores and hyphens read
    /// as the spaces they stand in for. Everything is cleaned and capped,
    /// and the person at the PC can edit the result before saving, so
    /// this only has to be a good starting point, never a guess the panel
    /// is stuck with.
    /// </summary>
    public static string DefaultLabel(string? fileDescription, string? productName, string? fileStem)
    {
        if (CleanLabel(fileDescription) is { } description)
        {
            return description;
        }

        if (CleanLabel(productName) is { } product)
        {
            return product;
        }

        var stem = fileStem?.Trim() ?? string.Empty;
        if (stem.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            stem = stem[..^".exe".Length];
        }

        return CleanLabel(stem.Replace('_', ' ').Replace('-', ' ')) ?? "App";
    }

    /// <summary>Whether two paths name the same program, the way Windows
    /// treats them: case-insensitively, and with either separator. One
    /// program gets one entry — a phone that wants it twice can place its
    /// tile twice.</summary>
    public static bool SamePath(string first, string second) =>
        string.Equals(
            first.Trim().Replace('/', '\\'),
            second.Trim().Replace('/', '\\'),
            StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The custom apps chosen at the PC, stored beside the pairing store in
/// their own file, so neither store's trouble can take the other down.
///
/// Saves are write-then-move like the pairing store, and a mutation only
/// lands in memory once its file is written, so the window never shows an
/// app a restart would lose. A corrupt file is not silently wiped: the
/// original is moved aside next to the store, the agent starts with no
/// custom apps, and <see cref="LoadWarning"/> lets the window say what
/// happened. A file that cannot even be read or preserved leaves the
/// store unavailable for changes rather than risking an overwrite of
/// whatever is there.
/// </summary>
public sealed class CustomAppStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _filePath;
    private readonly Func<string> _newId;
    private List<CustomApp> _apps;
    private readonly bool _unavailable;

    /// <param name="newId">The id source is a parameter so tests can force
    /// a collision; the agent uses the random one.</param>
    public CustomAppStore(string filePath, Func<string>? newId = null)
    {
        _filePath = filePath;
        _newId = newId ?? CustomAppRules.NewId;
        (_apps, LoadWarning, _unavailable) = Load(filePath);
    }

    /// <summary>What the window should tell the user about the store it
    /// loaded, or null when the file was fine (or simply not there yet).
    /// Names no path and no app.</summary>
    public string? LoadWarning { get; }

    /// <summary>The apps in the order they were added. Agent-side only:
    /// this carries the paths, so it never goes near the protocol.</summary>
    public IReadOnlyList<CustomApp> Apps
    {
        get
        {
            lock (_gate)
            {
                return [.. _apps];
            }
        }
    }

    /// <summary>The apps as the phone may see them: opaque id and label,
    /// in the order they were added. Empty when none were chosen.</summary>
    public IReadOnlyList<CustomAppState> States()
    {
        lock (_gate)
        {
            return _apps.Select(app => new CustomAppState(app.Id, app.Label)).ToList();
        }
    }

    /// <summary>What an id from the phone names. The shape is checked
    /// before the lookup, so a path or a script name is malformed rather
    /// than something searched for.</summary>
    public CustomAppLookup Lookup(string? id)
    {
        if (!CustomAppRules.IsValidId(id))
        {
            return new CustomAppLookup(CustomAppLookupStatus.MalformedId, null);
        }

        lock (_gate)
        {
            var app = _apps.FirstOrDefault(a => a.Id == id);
            return app is null
                ? new CustomAppLookup(CustomAppLookupStatus.Unknown, null)
                : new CustomAppLookup(CustomAppLookupStatus.Found, app);
        }
    }

    /// <summary>
    /// Registers a program the person at the PC picked. The caller has
    /// already checked the file is really on the disk; the shape, label,
    /// duplicate and cap rules are enforced here again, because this is
    /// the boundary the file on disk is written from. Throws only when
    /// the store file itself cannot be saved, with nothing changed in
    /// memory.
    /// </summary>
    public CustomAppAddResult TryAdd(string? executablePath, string? label, out CustomApp? added)
    {
        added = null;
        if (!CustomAppRules.IsExecutablePath(executablePath))
        {
            return CustomAppAddResult.InvalidPath;
        }

        if (CustomAppRules.CleanLabel(label) is not { } cleaned)
        {
            return CustomAppAddResult.InvalidLabel;
        }

        lock (_gate)
        {
            if (_unavailable)
            {
                return CustomAppAddResult.StoreUnavailable;
            }

            if (_apps.Any(app => CustomAppRules.SamePath(app.ExecutablePath, executablePath!)))
            {
                return CustomAppAddResult.Duplicate;
            }

            if (_apps.Count >= CustomAppRules.MaxApps)
            {
                return CustomAppAddResult.Full;
            }

            string id;
            do
            {
                id = _newId();
            }
            while (!CustomAppRules.IsValidId(id) || _apps.Any(app => app.Id == id));

            added = new CustomApp(id, cleaned, executablePath!.Trim());
            SaveLocked([.. _apps, added]);
            _apps = [.. _apps, added];
            return CustomAppAddResult.Added;
        }
    }

    /// <summary>Renames an app, keeping its id, so tiles already on the
    /// phone keep working and simply read the new label. False for an
    /// unknown id, an unusable label, or an unavailable store.</summary>
    public bool Rename(string id, string? label)
    {
        if (CustomAppRules.CleanLabel(label) is not { } cleaned)
        {
            return false;
        }

        lock (_gate)
        {
            var index = _apps.FindIndex(app => app.Id == id);
            if (_unavailable || index < 0)
            {
                return false;
            }

            var updated = _apps.ToList();
            updated[index] = updated[index] with { Label = cleaned };
            SaveLocked(updated);
            _apps = updated;
            return true;
        }
    }

    /// <summary>Removes an app. Its id stops working immediately, so a
    /// tile left on the phone gets an honest 404. The program itself is
    /// untouched. False for an unknown id or an unavailable store.</summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            var updated = _apps.Where(app => app.Id != id).ToList();
            if (_unavailable || updated.Count == _apps.Count)
            {
                return false;
            }

            SaveLocked(updated);
            _apps = updated;
            return true;
        }
    }

    private void SaveLocked(List<CustomApp> apps)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Write-then-move so a crash mid-write cannot truncate the store.
        var temp = _filePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(apps, JsonOptions));
        File.Move(temp, _filePath, overwrite: true);
    }

    private static (List<CustomApp> Apps, string? Warning, bool Unavailable) Load(string filePath)
    {
        List<CustomApp> stored;
        try
        {
            if (!File.Exists(filePath))
            {
                return ([], null, false);
            }

            stored = JsonSerializer.Deserialize<List<CustomApp>>(File.ReadAllText(filePath)) ?? [];
        }
        catch (JsonException)
        {
            // Kept, not wiped: the unreadable original moves aside, and
            // only a store that could be preserved may be written again.
            return PreserveCorrupt(filePath)
                ? ([], "The PC apps file could not be read, so no apps are listed. " +
                       "The original file was kept beside it, and apps can be added again.", false)
                : ([], "The PC apps file could not be read or set aside, so PC apps " +
                       "are unavailable this run rather than risk overwriting it.", true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ([], "The PC apps file could not be read, so PC apps are " +
                        "unavailable this run rather than risk overwriting it.", true);
        }

        // A hand-edited file might repeat an id or a program, name a
        // script, or hold more than the cap. Entries that break the rules
        // the window enforces are left out rather than launched; the file
        // itself is only rewritten by the next real change, so what was
        // there stays inspectable until then.
        var apps = new List<CustomApp>();
        foreach (var app in stored)
        {
            if (app is null
                || apps.Count >= CustomAppRules.MaxApps
                || !CustomAppRules.IsValidId(app.Id)
                || !CustomAppRules.IsExecutablePath(app.ExecutablePath)
                || CustomAppRules.CleanLabel(app.Label) is not { } label
                || apps.Any(a => a.Id == app.Id
                    || CustomAppRules.SamePath(a.ExecutablePath, app.ExecutablePath)))
            {
                continue;
            }

            apps.Add(app with { Label = label, ExecutablePath = app.ExecutablePath.Trim() });
        }

        return (apps, apps.Count == stored.Count
            ? null
            : "Some entries in the PC apps file were not usable programs and were left out.", false);
    }

    /// <summary>Moves an unreadable store aside under a name nothing else
    /// is using, so preserving it never destroys an earlier original.</summary>
    private static bool PreserveCorrupt(string filePath)
    {
        try
        {
            var aside = filePath + ".corrupt";
            for (var copy = 2; File.Exists(aside); copy++)
            {
                aside = $"{filePath}.corrupt-{copy}";
            }

            File.Move(filePath, aside);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
