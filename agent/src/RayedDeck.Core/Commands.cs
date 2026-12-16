using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RayedDeck.Core;

/// <summary>The modifier keys a command may hold. One chord only: there is
/// no sequence, macro, typed text or second key anywhere in a command.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>One key a command may press, from a bounded list. The virtual
/// key and whether Windows calls it an extended key are facts of the list,
/// never numbers a phone or a hand-edited file can supply.</summary>
public sealed record HotkeyKey(string Id, string Label, int VirtualKey, bool Extended = false);

/// <summary>One command as the agent can run it: a built-in Windows
/// shortcut or a hotkey chosen at the PC. <see cref="Kind"/> is "builtin"
/// or "hotkey", the spelling the protocol carries.</summary>
public sealed record CommandDefinition(
    string Id,
    string Label,
    string Kind,
    string Detail,
    string Icon,
    HotkeyModifiers Modifiers,
    string KeyId);

/// <summary>One hotkey the person at the PC made, as stored. It names keys
/// and nothing else: no program, path, argument, shell, script or URL has
/// a field to arrive in.</summary>
public sealed record CustomCommand(
    string Id, string Label, HotkeyModifiers Modifiers, string KeyId, string Icon);

public enum CommandLookupStatus
{
    MalformedId,
    Unknown,
    Found,
}

public sealed record CommandLookup(CommandLookupStatus Status, CommandDefinition? Command);

/// <summary>One key event in a chord, in the order it is sent.</summary>
public sealed record HotkeyEvent(int VirtualKey, bool Extended, bool KeyUp);

/// <summary>
/// The command rules, kept platform-free so every one is tested without
/// Windows.
///
/// This is the second place the fixed allowlist grows, and like PC apps it
/// grows only at the PC. The built-ins are fixed Windows shortcuts written
/// here; a custom command is one chord — modifiers plus one key from
/// <see cref="Keys"/> — made in the PC editor. The phone receives opaque
/// ids, labels and the shortcut's words, and a run request names an id
/// and nothing else, so a stolen LAN token can press the chords the PC's
/// owner already chose and cannot turn into a shell, a macro player or a
/// keyboard that types.
///
/// A shortcut sent is all the agent ever claims. Whether Game Bar is
/// enabled, whether a game is in front for it to record, and whether the
/// program in front acted on a custom chord are Windows' and that
/// program's business, so no message here says a recording started.
/// </summary>
public static class CommandRules
{
    public const int MaxCustomCommands = 24;
    public const int MaxLabelLength = 40;
    public const string BuiltinKind = "builtin";
    public const string HotkeyKind = "hotkey";

    /// <summary>
    /// Every key a custom hotkey may press: letters, digits, F1-F12, the
    /// navigation keys and the common punctuation. Bounded on purpose.
    /// Media and volume keys are not here (the panel has real controls
    /// for those), neither are the Windows keys themselves, Caps Lock,
    /// Num Lock or a numpad, and no key is named by a raw virtual-key
    /// number anywhere outside this list.
    /// </summary>
    public static IReadOnlyList<HotkeyKey> Keys { get; } = BuildKeys();

    private static List<HotkeyKey> BuildKeys()
    {
        var keys = new List<HotkeyKey>();
        for (var c = 'A'; c <= 'Z'; c++)
        {
            keys.Add(new HotkeyKey(c.ToString(), c.ToString(), c));
        }

        for (var c = '0'; c <= '9'; c++)
        {
            keys.Add(new HotkeyKey(c.ToString(), c.ToString(), c));
        }

        for (var i = 1; i <= 12; i++)
        {
            keys.Add(new HotkeyKey($"F{i}", $"F{i}", 0x6F + i)); // VK_F1 = 0x70
        }

        keys.AddRange(
        [
            new("SPACE", "Space", 0x20),
            new("ENTER", "Enter", 0x0D),
            new("ESCAPE", "Esc", 0x1B),
            new("TAB", "Tab", 0x09),
            new("BACKSPACE", "Backspace", 0x08),
            // The navigation cluster and Print Screen are extended keys:
            // without the flag Windows reads the numpad's twins.
            new("DELETE", "Delete", 0x2E, Extended: true),
            new("INSERT", "Insert", 0x2D, Extended: true),
            new("HOME", "Home", 0x24, Extended: true),
            new("END", "End", 0x23, Extended: true),
            new("PAGE_UP", "Page Up", 0x21, Extended: true),
            new("PAGE_DOWN", "Page Down", 0x22, Extended: true),
            new("LEFT", "Left", 0x25, Extended: true),
            new("UP", "Up", 0x26, Extended: true),
            new("RIGHT", "Right", 0x27, Extended: true),
            new("DOWN", "Down", 0x28, Extended: true),
            new("PRINT_SCREEN", "Print Screen", 0x2C, Extended: true),
            new("PERIOD", ".", 0xBE),
            new("COMMA", ",", 0xBC),
            new("SLASH", "/", 0xBF),
            new("BACKSLASH", "\\", 0xDC),
            new("SEMICOLON", ";", 0xBA),
            new("APOSTROPHE", "'", 0xDE),
            new("MINUS", "-", 0xBD),
            new("EQUALS", "=", 0xBB),
            new("LEFT_BRACKET", "[", 0xDB),
            new("RIGHT_BRACKET", "]", 0xDD),
            new("GRAVE", "`", 0xC0),
        ]);
        return keys;
    }

    public static HotkeyKey? Key(string? id) =>
        Keys.FirstOrDefault(key => key.Id == id);

    /// <summary>The shortcut in words, "Win+Shift+S". Modifiers keep one
    /// order everywhere — the tile, the editor and the phone all read the
    /// same chord the same way.</summary>
    public static string Detail(HotkeyModifiers modifiers, string keyId)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(HotkeyModifiers.Win))
        {
            parts.Add("Win");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Ctrl))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        parts.Add(Key(keyId)?.Label ?? keyId);
        return string.Join("+", parts);
    }

    /// <summary>A built-in's id: 32 lowercase hex characters derived from
    /// a namespaced name, so it is the same id on every PC and every run —
    /// a tile synced from the phone names the same shortcut after an
    /// agent update — while still being opaque on the wire.</summary>
    /// <summary>The one built-in whose state Windows can be asked
    /// about afterwards: Game Bar's start/stop recording, whose tile
    /// lights while a recording really runs.</summary>
    public static string RecordingCommandId => BuiltinId("start-stop-recording");

    public static string BuiltinId(string name) =>
        Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes($"ol-deck:command:{name}:v1")))[..32];

    private static CommandDefinition Builtin(
        string name, string label, string icon, HotkeyModifiers modifiers, string keyId) =>
        new(BuiltinId(name), label, BuiltinKind, Detail(modifiers, keyId), icon, modifiers, keyId);

    /// <summary>
    /// The fixed catalogue: documented Windows shortcuts only, each one a
    /// chord an ordinary program may send. The Game Bar four need Game Bar
    /// enabled in Windows settings, and recording needs a game or app
    /// window Game Bar will record — the editor says so where they are
    /// picked, and a run only ever reports that the shortcut was sent.
    /// Deliberately absent: Win+L and Ctrl+Alt+Delete, which Windows does
    /// not accept from injected input (the panel's Lock PC is the real
    /// call), and anything that shuts down, restarts or signs out.
    /// </summary>
    public static IReadOnlyList<CommandDefinition> Builtins { get; } =
    [
        Builtin("region-screenshot", "Region screenshot", "CAMERA",
            HotkeyModifiers.Win | HotkeyModifiers.Shift, "S"),
        Builtin("full-screenshot", "Full screenshot", "CAMERA",
            HotkeyModifiers.Win, "PRINT_SCREEN"),
        Builtin("game-bar", "Game Bar", "ACTIVITY",
            HotkeyModifiers.Win, "G"),
        Builtin("start-stop-recording", "Start/stop recording", "RECORD",
            HotkeyModifiers.Win | HotkeyModifiers.Alt, "R"),
        Builtin("recording-microphone", "Recording microphone", "SPEAKER",
            HotkeyModifiers.Win | HotkeyModifiers.Alt, "M"),
        Builtin("game-bar-screenshot", "Game Bar screenshot", "CAMERA",
            HotkeyModifiers.Win | HotkeyModifiers.Alt, "PRINT_SCREEN"),
        Builtin("task-view", "Task View", "DESKTOP",
            HotkeyModifiers.Win, "TAB"),
        Builtin("show-desktop", "Show desktop", "DESKTOP",
            HotkeyModifiers.Win, "D"),
        Builtin("emoji-panel", "Emoji panel", "KEYBOARD",
            HotkeyModifiers.Win, "PERIOD"),
        Builtin("clipboard-history", "Clipboard history", "CLIPBOARD",
            HotkeyModifiers.Win, "V"),
        Builtin("windows-search", "Windows search", "SEARCH",
            HotkeyModifiers.Win, "S"),
        Builtin("windows-settings", "Windows settings", "GEAR",
            HotkeyModifiers.Win, "I"),
    ];

    /// <summary>The label a typed name becomes, cleaned like every other
    /// tile label, or null when nothing printable remains.</summary>
    public static string? CleanLabel(string? label) =>
        Validation.CleanDisplayName(label, MaxLabelLength);

    /// <summary>
    /// Why a chord cannot be a custom command, or null when it can.
    /// A modifier alone is not a chord (the key is always one of
    /// <see cref="Keys"/>), a bare typing key would type into whatever is
    /// in front, and the secure-attention and lock chords are refused
    /// because Windows ignores them from injected input — a tile that
    /// silently does nothing is worse than no tile. F1-F12 and Print
    /// Screen may stand alone: they type nothing and are how games and
    /// recorders are usually bound.
    /// </summary>
    public static string? Problem(HotkeyModifiers modifiers, string? keyId)
    {
        if (Key(keyId) is not { } key)
        {
            return "Choose one key for the shortcut.";
        }

        if (modifiers is not (>= HotkeyModifiers.None
            and <= (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt
                | HotkeyModifiers.Shift | HotkeyModifiers.Win)))
        {
            return "Those modifiers are not ones a shortcut can hold.";
        }

        var ctrl = modifiers.HasFlag(HotkeyModifiers.Ctrl);
        var alt = modifiers.HasFlag(HotkeyModifiers.Alt);
        if (ctrl && alt && key.Id == "DELETE")
        {
            return "Windows does not accept Ctrl+Alt+Delete from a program, "
                + "so that tile could never work.";
        }

        if (modifiers.HasFlag(HotkeyModifiers.Win) && key.Id == "L")
        {
            return "Windows does not accept Win+L from a program. "
                + "The panel's Lock PC action is the real one.";
        }

        if (modifiers == HotkeyModifiers.None
            && !(key.Id.StartsWith('F') && key.Id.Length > 1 && key.Id != "F")
            && key.Id != "PRINT_SCREEN")
        {
            return "Add at least one modifier, so the tile sends a shortcut "
                + "rather than typing into the program in front. F1-F12 and "
                + "Print Screen may stand alone.";
        }

        return null;
    }

    /// <summary>A chord worth a second look before saving, or null. These
    /// are allowed — the person at the PC is choosing for their own
    /// machine — but the editor says what the tile will do first.</summary>
    public static string? Warning(HotkeyModifiers modifiers, string? keyId)
    {
        if (Key(keyId) is not { } key || Problem(modifiers, keyId) is not null)
        {
            return null;
        }

        if (Builtins.Any(b => b.Modifiers == modifiers && b.KeyId == key.Id))
        {
            return "That is already one of the built-in Windows shortcuts.";
        }

        if (modifiers.HasFlag(HotkeyModifiers.Alt) && key.Id == "F4")
        {
            return "Alt+F4 closes the program in front, from the phone too.";
        }

        if (modifiers.HasFlag(HotkeyModifiers.Shift) && key.Id == "DELETE")
        {
            return "Shift+Delete deletes for good in File Explorer, "
                + "past the Recycle Bin.";
        }

        if (modifiers.HasFlag(HotkeyModifiers.Alt) && key.Id == "TAB")
        {
            return "Alt+Tab switches to the previous window; the switcher "
                + "itself cannot be held open from a tile.";
        }

        if (modifiers.HasFlag(HotkeyModifiers.Win))
        {
            return "Windows keeps many Win chords for itself, so this may "
                + "open something of Windows' rather than reach an app.";
        }

        return null;
    }

    /// <summary>One custom command made safe, or null: an issued id, a
    /// printable label, a chord the rules allow and a drawn icon the
    /// panel knows. The store's load and the editor's save both come
    /// through here.</summary>
    public static CustomCommand? Valid(CustomCommand? command)
    {
        if (command is null
            || !CustomAppRules.IsValidId(command.Id)
            || CleanLabel(command.Label) is not { } label
            || Problem(command.Modifiers, command.KeyId) is not null
            || !PanelLayoutRules.IconNames.Contains(command.Icon))
        {
            return null;
        }

        return command with { Label = label };
    }

    public static CommandDefinition Definition(CustomCommand command) => new(
        command.Id, command.Label, HotkeyKind,
        Detail(command.Modifiers, command.KeyId), command.Icon,
        command.Modifiers, command.KeyId);

    // The modifier keys themselves. The left Windows key is an extended
    // key; Ctrl, Alt and Shift are the generic ones, which is what an
    // app's own hotkey registration listens for.
    private static IReadOnlyList<(HotkeyModifiers Modifier, int VirtualKey, bool Extended)>
        ModifierKeys
    { get; } =
        [
            (HotkeyModifiers.Win, 0x5B, true),
            (HotkeyModifiers.Ctrl, 0x11, false),
            (HotkeyModifiers.Alt, 0x12, false),
            (HotkeyModifiers.Shift, 0x10, false),
        ];

    /// <summary>
    /// A chord as key events: modifiers down in one fixed order, the key
    /// down, then every release in the exact reverse. Split into the
    /// press and the release so the sender can hold the chord for a
    /// moment — some of Windows' own shortcuts miss a chord that is up
    /// again in the same instant — and so a failed press can still be
    /// followed by the whole release, leaving no modifier stuck down.
    /// </summary>
    public static (IReadOnlyList<HotkeyEvent> Press, IReadOnlyList<HotkeyEvent> Release)
        Sequence(HotkeyModifiers modifiers, string keyId)
    {
        var key = Key(keyId)
            ?? throw new ArgumentOutOfRangeException(nameof(keyId), "Not a command key.");
        var press = ModifierKeys
            .Where(m => modifiers.HasFlag(m.Modifier))
            .Select(m => new HotkeyEvent(m.VirtualKey, m.Extended, KeyUp: false))
            .Append(new HotkeyEvent(key.VirtualKey, key.Extended, KeyUp: false))
            .ToList();
        var release = press.AsEnumerable().Reverse()
            .Select(e => e with { KeyUp = true })
            .ToList();
        return (press, release);
    }
}

/// <summary>
/// The custom hotkeys made at the PC, in their own file beside the other
/// stores and kept the same way: write-then-move saves, a mutation only
/// in memory once its file is written, a corrupt original moved aside
/// rather than wiped, and a file that cannot be read or preserved leaves
/// the store unavailable for changes. Built-ins are not stored at all;
/// they are the catalogue in <see cref="CommandRules"/>, so an update can
/// never strand a tile on a stale copy of one.
/// </summary>
public sealed class CommandStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _filePath;
    private readonly Func<string> _newId;
    private List<CustomCommand> _commands;
    private readonly bool _unavailable;

    /// <param name="newId">A parameter so tests can force a collision.</param>
    public CommandStore(string filePath, Func<string>? newId = null)
    {
        _filePath = filePath;
        _newId = newId ?? CustomAppRules.NewId;
        (_commands, LoadWarning, _unavailable) = Load(filePath);
    }

    public string? LoadWarning { get; }

    public IReadOnlyList<CustomCommand> Custom
    {
        get
        {
            lock (_gate)
            {
                return [.. _commands];
            }
        }
    }

    /// <summary>Everything a tile may name: the built-ins, then the
    /// custom hotkeys in the order they were made.</summary>
    public IReadOnlyList<CommandDefinition> All()
    {
        lock (_gate)
        {
            return [.. CommandRules.Builtins, .. _commands.Select(CommandRules.Definition)];
        }
    }

    /// <summary>The commands as the phone may see them: id, label, kind,
    /// the shortcut's words and an icon name. No key codes.</summary>
    public IReadOnlyList<CommandState> States() => All()
        .Select(c => new CommandState(c.Id, c.Label, c.Kind, c.Detail, c.Icon))
        .ToList();

    /// <summary>What an id from the phone names. The shape is checked
    /// before the lookup, so a path or a chord dressed as an id is
    /// malformed rather than something searched for.</summary>
    public CommandLookup Lookup(string? id)
    {
        if (!CustomAppRules.IsValidId(id))
        {
            return new CommandLookup(CommandLookupStatus.MalformedId, null);
        }

        var command = All().FirstOrDefault(c => c.Id == id);
        return command is null
            ? new CommandLookup(CommandLookupStatus.Unknown, null)
            : new CommandLookup(CommandLookupStatus.Found, command);
    }

    /// <summary>Makes a hotkey, or says why not. The editor has already
    /// checked the chord; the rules are enforced again here, because
    /// this is the boundary the file is written from.</summary>
    public string? TryAdd(
        string? label, HotkeyModifiers modifiers, string? keyId, string? icon,
        out CustomCommand? added)
    {
        added = null;
        if (CommandRules.CleanLabel(label) is not { } cleaned)
        {
            return "Give the command a name the phone can show.";
        }

        if (CommandRules.Problem(modifiers, keyId) is { } problem)
        {
            return problem;
        }

        lock (_gate)
        {
            if (_unavailable)
            {
                return "The commands file could not be read this run, so commands "
                    + "cannot be changed rather than risk overwriting it.";
            }

            if (_commands.Count >= CommandRules.MaxCustomCommands)
            {
                return $"There are already {CommandRules.MaxCustomCommands} custom "
                    + "commands, which is the limit. Remove one first.";
            }

            string id;
            do
            {
                id = _newId();
            }
            while (!CustomAppRules.IsValidId(id)
                || _commands.Any(c => c.Id == id)
                || CommandRules.Builtins.Any(c => c.Id == id));

            added = new CustomCommand(id, cleaned, modifiers, keyId!,
                PanelLayoutRules.IconNames.Contains(icon) ? icon! : "KEYBOARD");
            SaveLocked([.. _commands, added]);
            _commands = [.. _commands, added];
            return null;
        }
    }

    /// <summary>Changes a hotkey under its own id, so tiles already on
    /// the phone keep working and press the new chord. A built-in has no
    /// entry here and cannot be changed.</summary>
    public string? TryUpdate(
        string id, string? label, HotkeyModifiers modifiers, string? keyId, string? icon)
    {
        if (CommandRules.CleanLabel(label) is not { } cleaned)
        {
            return "Give the command a name the phone can show.";
        }

        if (CommandRules.Problem(modifiers, keyId) is { } problem)
        {
            return problem;
        }

        lock (_gate)
        {
            var index = _commands.FindIndex(c => c.Id == id);
            if (_unavailable || index < 0)
            {
                return "That command is not on this PC any more.";
            }

            var updated = _commands.ToList();
            updated[index] = new CustomCommand(id, cleaned, modifiers, keyId!,
                PanelLayoutRules.IconNames.Contains(icon) ? icon! : "KEYBOARD");
            SaveLocked(updated);
            _commands = updated;
            return null;
        }
    }

    /// <summary>Removes a hotkey. Its id stops working immediately, so a
    /// tile left on the phone gets an honest 404.</summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            var updated = _commands.Where(c => c.Id != id).ToList();
            if (_unavailable || updated.Count == _commands.Count)
            {
                return false;
            }

            SaveLocked(updated);
            _commands = updated;
            return true;
        }
    }

    /// <summary>The file's own shape: modifiers as words, so the store a
    /// person opens reads as the chords they made, and a hand-edited
    /// number cannot name a modifier that does not exist.</summary>
    private sealed record Stored(
        string Id, string Label, List<string> Modifiers, string Key, string Icon);

    private static Stored ToStored(CustomCommand command) => new(
        command.Id,
        command.Label,
        Enum.GetValues<HotkeyModifiers>()
            .Where(m => m != HotkeyModifiers.None && command.Modifiers.HasFlag(m))
            .Select(m => m.ToString())
            .ToList(),
        command.KeyId,
        command.Icon);

    private static CustomCommand? FromStored(Stored? stored)
    {
        if (stored is null || stored.Modifiers is null)
        {
            return null;
        }

        var modifiers = HotkeyModifiers.None;
        foreach (var word in stored.Modifiers)
        {
            if (!Enum.TryParse<HotkeyModifiers>(word, ignoreCase: false, out var modifier)
                || modifier == HotkeyModifiers.None
                || !Enum.IsDefined(modifier))
            {
                return null;
            }

            modifiers |= modifier;
        }

        return CommandRules.Valid(new CustomCommand(
            stored.Id, stored.Label, modifiers, stored.Key, stored.Icon));
    }

    private void SaveLocked(List<CustomCommand> commands)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = _filePath + ".tmp";
        File.WriteAllText(temp,
            JsonSerializer.Serialize(commands.Select(ToStored).ToList(), JsonOptions));
        File.Move(temp, _filePath, overwrite: true);
    }

    private static (List<CustomCommand> Commands, string? Warning, bool Unavailable)
        Load(string filePath)
    {
        List<Stored> stored;
        try
        {
            if (!File.Exists(filePath))
            {
                return ([], null, false);
            }

            stored = JsonSerializer.Deserialize<List<Stored>>(File.ReadAllText(filePath)) ?? [];
        }
        catch (JsonException)
        {
            return PreserveCorrupt(filePath)
                ? ([], "The commands file could not be read, so no custom commands "
                       + "are listed. The original file was kept beside it, and "
                       + "commands can be made again.", false)
                : ([], "The commands file could not be read or set aside, so custom "
                       + "commands are unavailable this run rather than risk "
                       + "overwriting it.", true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ([], "The commands file could not be read, so custom commands are "
                        + "unavailable this run rather than risk overwriting it.", true);
        }

        // A hand-edited file might repeat an id, borrow a built-in's,
        // name a chord the rules refuse or hold more than the cap. Those
        // entries are left out rather than pressed.
        var commands = new List<CustomCommand>();
        foreach (var entry in stored)
        {
            if (commands.Count >= CommandRules.MaxCustomCommands
                || FromStored(entry) is not { } command
                || commands.Any(c => c.Id == command.Id)
                || CommandRules.Builtins.Any(c => c.Id == command.Id))
            {
                continue;
            }

            commands.Add(command);
        }

        return (commands, commands.Count == stored.Count
            ? null
            : "Some entries in the commands file were not usable shortcuts and were left out.",
            false);
    }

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
