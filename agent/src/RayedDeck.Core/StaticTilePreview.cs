namespace RayedDeck.Core;

/// <summary>One sample list row: a name, the figure at its right, and a
/// bar fraction where the phone draws a bar under the row.</summary>
public sealed record StaticPreviewRow(string Label, string Value, double? Fraction = null);

/// <summary>One sample mixer channel.</summary>
public sealed record StaticPreviewFader(string Label, double Fraction, bool Muted = false);

/// <summary>
/// Everything the PC editor needs to draw one tile as the phone draws
/// it, without a single live reading. <see cref="Elements"/> is the
/// contract elements this tile really shows (a stat's graph or bar
/// only in that style); the rest is the fixed sample content those
/// elements wear, so no element can be blank because the PC happened
/// to be idle, a counter was missing, or nothing was playing.
/// </summary>
public sealed record StaticTileSample(
    IReadOnlyList<string> Elements,
    string Value,
    string Detail,
    string Body,
    IReadOnlyList<double> Series,
    double SeriesMax,
    bool Stress,
    double? BarFraction,
    string? BarLabel,
    IReadOnlyList<StaticPreviewRow> Rows,
    IReadOnlyList<StaticPreviewFader> Faders,
    double ProgressFraction,
    double VolumeFraction)
{
    /// <summary>The words of the elements that are words beyond the
    /// value and the detail — a date, a temperature, a ping, a device
    /// choice — by element id, so every element the editor offers has
    /// visible sample content in Core, where it is tested, rather than
    /// in a renderer no test can run.</summary>
    public IReadOnlyDictionary<string, string> Texts { get; init; } =
        new Dictionary<string, string>();
}

/// <summary>
/// The PC layout editor's static phone replica, as pure data.
///
/// The user asked for this plainly: the tiles in the agent layout
/// editor do not need to be exactly live with the phone, they should
/// be static, look like what the phone shows, and every element that
/// will be seen on the mobile should be visible there and editable.
/// The v0.7.1 preview drew the sampler's live reading instead, so a
/// dead sampler, an unavailable GPU, no playing track or an empty
/// process list left holes exactly where the user needed to drag an
/// element. Here the sample is deterministic — the same 42% CPU, the
/// same waveform, the same sample track on every PC and every open —
/// and the editor labels it "Static preview — sample values", so a
/// sample number can never be mistaken for a measurement. Nothing
/// here is ever sent to the phone; the wire carries real readings or
/// honest nulls only.
///
/// The user's own words stay real: titles, subtitle overrides, note
/// text, shortcut and app labels and icons come from the tile itself
/// in the renderer. A subtitle override replaces the sample detail
/// line it replaces on the phone. The hardware sample is the
/// phone editor's own, word for word — Sample CPU at 58°C and
/// 42%, Sample GPU at 62°C and 57% — so the header's fixed slots
/// can be arranged here exactly as there; it is labelled sample
/// values throughout, and a live PC with no trustworthy CPU
/// sensor still reports no temperature at all.
/// </summary>
public static class StaticTilePreview
{
    /// <summary>The words the editor puts beside the canvas and the tile
    /// editor, so the sample is labelled wherever it is seen.</summary>
    public const string Label = "Static preview — sample values";

    // Fixed waveforms, not measurements: a minute that looks like a
    // minute, with a rise the stress colours can be seen on.
    public static readonly IReadOnlyList<double> CpuSeries =
    [
        18, 26, 21, 34, 46, 38, 52, 63, 55, 42, 35, 48, 66, 78, 70, 54,
        44, 36, 30, 41, 55, 69, 80, 74, 60, 48, 39, 45, 38, 44, 42,
    ];

    public static readonly IReadOnlyList<double> GpuSeries =
    [
        26, 34, 29, 44, 58, 66, 57, 48, 62, 74, 65, 52, 61, 78, 86, 76,
        64, 55, 47, 59, 72, 82, 88, 79, 68, 59, 52, 60, 64, 59, 57,
    ];

    // Download in Mb/s, auto-scaled by the renderer as on the phone.
    public static readonly IReadOnlyList<double> NetworkSeries =
    [
        12, 18, 15, 26, 41, 38, 55, 72, 64, 48, 36, 44, 61, 84, 92, 78,
        63, 52, 47, 58, 74, 88, 96, 85, 70, 59, 66, 79, 84, 81, 84,
    ];

    /// <summary>The sort chips the Top processes card carries.</summary>
    public static readonly IReadOnlyList<string> ProcessChips = ["CPU", "RAM", "GPU"];

    /// <summary>Shortcuts button words for a card whose ids name none —
    /// a valid card always names four, so this is only a floor.</summary>
    public static readonly IReadOnlyList<string> ShortcutFallbacks =
        ["Chrome", "Files", "VS Code", "Settings"];

    // Four drive slots and six process slots, every slot the editor
    // can arrange, and nine mixer channels beside the master: a slot
    // with no sample in it would be an element nobody could see to
    // drag, which is the hole the static sample exists to close.
    private static readonly IReadOnlyList<StaticPreviewRow> StorageRows =
    [
        new("C:", "152 GB free · 68%", 0.68),
        new("D:", "605 GB free · 34%", 0.34),
        new("E:", "88 GB free · 81%", 0.81),
        new("F:", "1.2 TB free · 12%", 0.12),
    ];

    private static readonly IReadOnlyList<StaticPreviewRow> ProcessRows =
    [
        new("Chrome", "18.4%"),
        new("VS Code", "9.2%"),
        new("Spotify", "4.1%"),
        new("Discord", "2.3%"),
        new("Explorer", "1.8%"),
        new("Steam", "1.1%"),
    ];

    // Master first, as on the phone; one muted channel so the muted
    // state is visible while arranging, too.
    private static readonly IReadOnlyList<StaticPreviewFader> MixerFaders =
    [
        new("Master", 0.65),
        new("Chrome", 0.80),
        new("Spotify", 0.55),
        new("Game", 0.90),
        new("Discord", 0.35),
        new("System", 0.20, Muted: true),
        new("Browser", 0.70),
        new("Call", 0.45),
        new("Editor", 0.60),
        new("Music", 0.85),
    ];

    // Every display slot the brightness mixer can arrange, sample
    // names a person can tell apart while dragging and one the
    // renderer draws unavailable, so that state is visible too. The
    // fader's muted flag carries it; the words never call a display
    // muted.
    private static readonly IReadOnlyList<StaticPreviewFader> DisplayFaders =
    [
        new("Sample laptop", 0.72),
        new("Sample monitor", 0.85),
        new("Sample side", 0.60),
        new("Sample top", 0.45),
        new("Sample TV", 0.90),
        new("Sample spare", 0.30, Muted: true),
        new("Sample desk", 0.65),
        new("Sample wall", 0.55),
    ];

    /// <summary>Which hardware a tile names, if any: "CPU" or
    /// "GPU" for the cards and their stats, null for the rest. One
    /// answer for the editor's explicit name field and the preview
    /// title, so the two cannot offer different tiles a name.</summary>
    public static string? HardwareOf(PanelTile tile) => tile.Kind switch
    {
        TileKind.Cpu or TileKind.CpuHistory => "CPU",
        TileKind.Gpu => "GPU",
        TileKind.Stat => tile.Config.Stat switch
        {
            StatMetric.Cpu => "CPU",
            StatMetric.Gpu => "GPU",
            _ => null,
        },
        _ => null,
    };

    /// <summary>A hardware tile's preview title: the user's own name
    /// (<c>titleOverride</c>, the one field the phone renders the
    /// hardware name from) where they set one, the labelled sample
    /// otherwise — never this PC's real name invented into a sample,
    /// and never the sample again in the detail line under it.</summary>
    public static string HardwareTitle(PanelTile tile) =>
        tile.Config.TitleOverride
        ?? (HardwareOf(tile) is { } hardware
            ? $"Sample {hardware}"
            : PanelLayoutRules.Title(tile));

    /// <summary>The contract elements this tile shows: every one of its
    /// kind's, except a stat's graph and bar, which the phone draws
    /// only in that style — a Number stat has no graph to arrange.</summary>
    public static IReadOnlyList<string> ElementsFor(PanelTile tile) =>
        PanelLayoutRules.ElementsFor(tile.Kind)
            .Where(id => tile.Kind != TileKind.Stat
                || id switch
                {
                    "graph" => tile.Config.Style == StatStyle.Graph,
                    "bar" => tile.Config.Style == StatStyle.Meter,
                    _ => true,
                })
            .ToList();

    /// <summary>One tile's sample. Settings only shape the clock, the
    /// way they shape it on the phone; everything else is fixed.</summary>
    public static StaticTileSample For(PanelTile tile, PanelSettings settings)
    {
        var sample = tile.Kind switch
        {
            TileKind.Clock => Sample(
                value: settings.Use24HourClock
                    ? settings.ShowClockSeconds ? "21:45:08" : "21:45"
                    : settings.ShowClockSeconds ? "9:45:08 PM" : "9:45 PM",
                detail: "PC uptime 6h 24m"),
            // Sample hardware names, said as samples: the live cards
            // carry the processor's and adapter's real names, and an
            // editor approximation never invents this PC's.
            TileKind.Cpu or TileKind.CpuHistory => Sample(
                value: "42%",
                detail: "Last 19 seconds",
                series: CpuSeries, stress: true),
            TileKind.Memory => Sample(
                value: "63%", detail: "10.1 GB of 16.0 GB", bar: 0.63),
            TileKind.SystemMemory => Sample(
                value: "63%",
                detail: "10.1 GB used",
                bar: 0.63),
            TileKind.Network or TileKind.SystemNetwork => Sample(
                value: "↓ 84 Mb/s",
                detail: "Sample connection",
                series: NetworkSeries, seriesMax: 100),
            TileKind.Media => Sample(
                body: "Midnight Drive\nSample Artist\nSample album", progress: 0.42),
            TileKind.Shortcuts => Sample(),
            TileKind.Volume => Sample(
                value: "65%", detail: "Sample speakers", volume: 0.65),
            TileKind.Storage => Sample(rows: StorageRows),
            TileKind.Processes => Sample(rows: ProcessRows),
            TileKind.Gpu => Sample(
                value: "57%",
                detail: "VRAM · 3D engine",
                series: GpuSeries, stress: true,
                bar: 0.54, barLabel: "54%"),
            TileKind.AppVolume => Sample(faders: MixerFaders, volume: 0.65),
            TileKind.Brightness => Sample(
                value: "72%",
                detail: tile.Config.DisplayLabel ?? "Sample display",
                volume: 0.72),
            TileKind.BrightnessMixer => Sample(
                detail: "Sample displays", faders: DisplayFaders),
            TileKind.Stat => Stat(tile),
            TileKind.Note => Sample(body: string.IsNullOrWhiteSpace(tile.Config.Note)
                ? "Sample note\n- First point\n- Second point"
                : tile.Config.Note),
            _ => Sample(), // Action, PC app, command: icon and the user's words.
        };
        var shown = sample with
        {
            Elements = ElementsFor(tile),
            // The user's subtitle replaces the detail line it replaces
            // on the phone. The clock keeps its date and a note keeps
            // its body in the renderer, as they do there.
            Detail = tile.Config.SubtitleOverride is { } subtitle
                && tile.Kind is not (TileKind.Clock or TileKind.Note
                    or TileKind.Action or TileKind.PcApp or TileKind.Command
                    or TileKind.TaskbarApp or TileKind.WindowsControl)
                    ? subtitle
                    : sample.Detail,
        };
        return shown with { Texts = TextsFor(tile, shown) };
    }

    private static IReadOnlyDictionary<string, string> TextsFor(
        PanelTile tile, StaticTileSample sample)
    {
        var lines = sample.Body.Split('\n');
        string Line(int index) => index < lines.Length ? lines[index] : string.Empty;
        return tile.Kind switch
        {
            TileKind.Clock => new Dictionary<string, string>
            {
                ["date"] = "Tuesday, 15 December",
                ["ci"] = "CI · sample build passing",
            },
            TileKind.Cpu or TileKind.CpuHistory => new Dictionary<string, string>
            {
                ["temperature"] = "58°C",
            },
            TileKind.Memory or TileKind.SystemMemory => new Dictionary<string, string>
            {
                ["extra"] = "5.9 GB available",
            },
            TileKind.Network or TileKind.SystemNetwork => new Dictionary<string, string>
            {
                ["ping"] = "18 ms",
                ["down"] = "↓ 84 Mb/s",
                ["up"] = "↑ 12 Mb/s",
            },
            TileKind.Media => new Dictionary<string, string>
            {
                ["track"] = Line(0),
                ["artist"] = Line(1),
                ["subtitle"] = tile.Config.SubtitleOverride ?? string.Empty,
                ["switch"] = "Switch app",
            },
            TileKind.Shortcuts => new Dictionary<string, string>
            {
                ["subtitle"] = sample.Detail,
            },
            TileKind.Volume => new Dictionary<string, string>
            {
                ["mute"] = "Mute",
                ["output"] = "Output · Sample speakers",
                ["input"] = "Input · Sample microphone",
            },
            TileKind.Storage => new Dictionary<string, string>
            {
                ["subtitle"] = sample.Detail,
                ["more"] = "+1 more drive",
            },
            TileKind.Processes => new Dictionary<string, string>
            {
                ["subtitle"] = sample.Detail,
            },
            TileKind.Gpu => new Dictionary<string, string>
            {
                ["temperature"] = "62°C",
                ["barValue"] = sample.BarLabel ?? "54%",
            },
            TileKind.AppVolume => new Dictionary<string, string>
            {
                ["paging"] = "‹  1 / 3  ›",
            },
            TileKind.Brightness => new Dictionary<string, string>
            {
                ["selector"] = tile.Config.DisplayLabel ?? "First controllable display",
            },
            TileKind.BrightnessMixer => new Dictionary<string, string>
            {
                ["paging"] = "‹  1 / 2  ›",
            },
            _ => new Dictionary<string, string>(),
        };
    }

    private static StaticTileSample Stat(PanelTile tile) => tile.Config.Stat switch
    {
        StatMetric.Cpu => Sample(
            value: "42%", detail: "CPU · 58°C",
            series: CpuSeries, stress: true, bar: 0.42),
        StatMetric.Gpu => Sample(
            value: "57%", detail: "GPU · 3D · 62°C",
            series: GpuSeries, stress: true, bar: 0.57),
        StatMetric.Memory => Sample(
            value: "63%", detail: "10.1 GB of 16.0 GB", bar: 0.63),
        StatMetric.Network => Sample(
            value: "↓ 84 Mb/s", detail: "↑ 12 Mb/s · ping 18 ms",
            series: NetworkSeries, seriesMax: 100),
        StatMetric.Ping => Sample(value: "18 ms", detail: "ICMP to 1.1.1.1"),
        StatMetric.Battery => Sample(value: "82%", detail: "Phone battery", bar: 0.82),
        StatMetric.Uptime => Sample(value: "6h 24m", detail: "Since Windows started"),
        StatMetric.Drive => Sample(
            value: "68%",
            detail: $"{tile.Config.Drive ?? "C:"} · 152 GB free",
            bar: 0.68),
        _ => Sample(value: "42%", detail: "Sample stat", bar: 0.42),
    };

    private static StaticTileSample Sample(
        string value = "",
        string detail = "",
        string body = "",
        IReadOnlyList<double>? series = null,
        double seriesMax = 100,
        bool stress = false,
        double? bar = null,
        string? barLabel = null,
        IReadOnlyList<StaticPreviewRow>? rows = null,
        IReadOnlyList<StaticPreviewFader>? faders = null,
        double progress = 0,
        double volume = 0) =>
        new([], value, detail, body, series ?? [], seriesMax, stress,
            bar, barLabel, rows ?? [], faders ?? [], progress, volume);
}
