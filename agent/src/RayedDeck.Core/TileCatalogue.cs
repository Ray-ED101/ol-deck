namespace RayedDeck.Core;

/// <summary>One catalogue entry whole: the section it is offered in, the
/// words it is offered under, and the exact tile adding it makes. The
/// words and the config travel together so an entry can never promise
/// one tile and add another.</summary>
public sealed record CatalogueEntry(
    TileLibraryCategory Category,
    string Key,
    string Label,
    string Detail,
    TileKind Kind,
    TileConfig Config);

/// <summary>
/// The PC editor's catalogue as pure data, after the v0.7.1 audit.
///
/// What the audit found, and what this fixes. Actions, PC apps and
/// commands are buttons and correctly have no graph anywhere; their
/// details now say button where that could be doubted. A stat entry
/// used to read "Number, Meter, Graph" and silently add a Number tile
/// — the style was only findable later in the inspector — so every
/// style a metric can honestly wear is now its own entry, labelled
/// with the style it adds ("CPU — Graph"), and a drive offers its
/// number and its meter separately instead of only the meter. The
/// card pairs that share a placed title are told apart by size and by
/// what they show (CPU beside CPU history,
/// compact and detailed Memory, compact and large Network), and every
/// detail names the shapes the card really draws. No two entries are
/// the same category, label and config; that is tested, dynamic
/// command and PC app entries included, because two entries a person
/// cannot tell apart are a catalogue bug whatever made them.
///
/// PC apps and commands are dynamic (chosen and made at the PC), so
/// they come through here too rather than being spelled again in the
/// window: one entry per registered id, the id in the config being
/// what tells two similarly labelled programs apart.
/// </summary>
public static class TileCatalogue
{
    /// <summary>The built-in cards, every one on every page.</summary>
    public static IReadOnlyList<CatalogueEntry> Cards(IReadOnlyList<string> homeShortcutIds) =>
        PanelLayoutRules.BuiltInKinds.Select(kind => new CatalogueEntry(
            TileLibraryCategory.Cards,
            $"card:{kind}",
            PanelLayoutRules.CatalogueLabel(kind),
            PanelLayoutRules.CatalogueDetail(kind),
            kind,
            kind == TileKind.Shortcuts
                ? new TileConfig { ShortcutIds = [.. homeShortcutIds] }
                : new TileConfig())).ToList();

    /// <summary>The fixed actions and the fixed Windows panel
    /// controls. Buttons, all of them: no action has a reading to
    /// graph, and the detail says what tapping does — an app lit while
    /// it runs and closed gracefully on a second tap, a real toggle
    /// behind its guard, an action, or unavailable — said before the
    /// tile is added rather than discovered after.</summary>
    public static IReadOnlyList<CatalogueEntry> Actions() =>
    [
        .. DeckActions.Catalogue.Select(action => new CatalogueEntry(
            TileLibraryCategory.Actions,
            $"action:{action.Id}",
            action.Title,
            DeckActions.IsApp(action.Id)
                ? $"{action.Subtitle} · button, no graph; lit while it runs, "
                  + "a tap then closes it gracefully"
                : $"{action.Subtitle} · button, no graph",
            TileKind.Action,
            new TileConfig { ActionId = action.Id })),
        .. WindowsControls.All.Select(control => new CatalogueEntry(
            TileLibraryCategory.Actions,
            $"windows-control:{control.Id}",
            control.Label,
            control.Kind switch
            {
                WindowsControlKind.Toggle =>
                    "Real on/off toggle · button, no graph; lit while on, "
                    + "unavailable said honestly where Windows refuses",
                WindowsControlKind.Unavailable =>
                    "Unavailable · button, no graph; the connection carrying "
                    + "ol-deck is never switched off",
                _ => $"{control.Subtitle} · button, no graph",
            },
            TileKind.WindowsControl,
            new TileConfig { ControlId = control.Id, Icon = control.Icon })),
    ];

    /// <summary>One entry per metric and style the metric can honestly
    /// wear, drives included. Choosing the entry is choosing the
    /// style; nothing is added silently.</summary>
    public static IReadOnlyList<CatalogueEntry> Stats(IReadOnlyList<string> drives)
    {
        var entries = new List<CatalogueEntry>();
        foreach (var metric in new[]
                 {
                     StatMetric.Cpu, StatMetric.Gpu, StatMetric.Memory,
                     StatMetric.Network, StatMetric.Ping, StatMetric.Battery,
                     StatMetric.Uptime,
                 })
        {
            foreach (var style in PanelLayoutRules.StatStyles(metric))
            {
                entries.Add(new CatalogueEntry(
                    TileLibraryCategory.Stats,
                    $"stat:{metric}:{style}",
                    $"{PanelLayoutRules.StatLabel(metric)} — {StyleLabel(style)}",
                    StatDetail(metric, style),
                    TileKind.Stat,
                    new TileConfig { Stat = metric, Style = style }));
            }
        }

        foreach (var drive in drives.Distinct(StringComparer.Ordinal))
        {
            foreach (var style in PanelLayoutRules.StatStyles(StatMetric.Drive))
            {
                entries.Add(new CatalogueEntry(
                    TileLibraryCategory.Stats,
                    $"drive:{drive}:{style}",
                    $"Drive {drive} — {StyleLabel(style)}",
                    style == StatStyle.Meter
                        ? "Space used as a usage bar"
                        : "Space used as a number",
                    TileKind.Stat,
                    new TileConfig { Stat = StatMetric.Drive, Style = style, Drive = drive }));
            }
        }

        return entries;
    }

    public static IReadOnlyList<CatalogueEntry> Notes() =>
    [
        new(TileLibraryCategory.Notes, "note", "Note",
            "Your own words, up to 140 characters; no graph",
            TileKind.Note, new TileConfig { Note = "New note" }),
    ];

    public static CatalogueEntry PcApp(string id, string label, string detail) => new(
        TileLibraryCategory.PcApps, $"app:{id}", label,
        $"{detail} · program button; lit while it runs, a tap then "
        + "closes it gracefully", TileKind.PcApp,
        new TileConfig { AppId = id, AppLabel = label });

    // There is deliberately no taskbar entry any more: every app
    // shortcut toggles now, so a pinned section would only offer the
    // same programs a second way. The taskbar kind, its state and its
    // endpoints stay for a tile already saved, which keeps working
    // and stays editable; it simply cannot be newly added.

    public static CatalogueEntry Command(CommandDefinition command) => new(
        TileLibraryCategory.Commands, $"command:{command.Id}", command.Label,
        $"{command.Detail} · shortcut button", TileKind.Command,
        new TileConfig
        {
            CommandId = command.Id,
            CommandLabel = command.Label,
            CommandDetail = command.Detail,
            Icon = command.Icon,
        });

    /// <summary>Every static entry plus the given dynamic ones, for the
    /// uniqueness rule and anything that needs the whole catalogue.</summary>
    public static IReadOnlyList<CatalogueEntry> All(
        IReadOnlyList<string> homeShortcutIds,
        IReadOnlyList<string> drives,
        IEnumerable<CatalogueEntry>? dynamic = null) =>
    [
        .. Cards(homeShortcutIds), .. Actions(), .. Stats(drives), .. Notes(),
        .. dynamic ?? [],
    ];

    /// <summary>An entry's identity for the no-duplicates rule: its
    /// section, its label, and every config field that says which tile
    /// it makes.</summary>
    public static string Fingerprint(CatalogueEntry entry)
    {
        var c = entry.Config;
        return string.Join('|',
            entry.Category, entry.Label, entry.Kind,
            c.ActionId ?? "", c.Stat?.ToString() ?? "", c.Style?.ToString() ?? "",
            c.Drive ?? "", c.AppId ?? "", c.CommandId ?? "", c.Note ?? "",
            c.DisplayId ?? "", c.TaskbarId ?? "", c.ControlId ?? "",
            c.SliderOrientation?.ToString() ?? "",
            string.Join(',', c.ShortcutIds));
    }

    public static string StyleLabel(StatStyle style) => style switch
    {
        StatStyle.Meter => "Meter (bar)",
        StatStyle.Graph => "Graph",
        _ => "Number",
    };

    private static string StatDetail(StatMetric metric, StatStyle style)
    {
        var what = metric switch
        {
            StatMetric.Cpu => "Processor percent",
            StatMetric.Gpu => "GPU percent",
            StatMetric.Memory => "RAM used",
            StatMetric.Network => "Download rate",
            StatMetric.Ping => "Ping in milliseconds",
            StatMetric.Battery => "Phone battery percent",
            _ => "How long the PC has been up",
        };
        return style switch
        {
            StatStyle.Graph => $"{what} with its real history graph",
            StatStyle.Meter => $"{what} with a usage bar",
            _ => $"{what} as a number only",
        };
    }
}
