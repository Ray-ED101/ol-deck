using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>v0.7.6, the real PC's two verdicts on v0.7.5: the editor
/// library squeezed to a sliver, and a running LibreHardwareMonitor
/// showing no CPU temperature. The allocation arithmetic and the
/// sensor parsing are pure and tested here; WPF rendering, WMI and
/// the monitor's own server are Windows behaviour no Linux test
/// proves, and the real PC is the proof.</summary>
public class V076Tests
{
    // The left column's height at the sizes that matter: the window
    // less its title bar, toolbar, status line and margins, about
    // 152 units. The screenshot was a 720-tall window; 640 is the
    // editor's own minimum.
    private static double Column(double window) => window - 152;

    [Fact]
    public void TheLibraryKeepsRealHeightAtTheScreenshotSize()
    {
        // Search box and chips in two rows, the pages over the canvas
        // where they cost the library nothing: v0.7.5 left this list
        // a few units; it now holds several whole entries and scrolls
        // the rest, search included.
        Assert.True(WindowLayout.EditorLibraryHeight(Column(720), 2) >= 360);
    }

    [Fact]
    public void TheLibrarySurvivesTheMinimumWindowSqueezed()
    {
        // Minimum height, chips wrapped to three rows in a narrow
        // column: still whole entries, never a sliver, and never
        // negative however small a work area is.
        Assert.True(WindowLayout.EditorLibraryHeight(
            Column(WindowLayout.MinimumEditorHeight), 3) >= 240);
        Assert.Equal(0, WindowLayout.EditorLibraryHeight(120, 3));
        Assert.Equal(
            WindowLayout.EditorLibraryHeight(600, 6),
            WindowLayout.EditorLibraryHeight(600, 99));
    }

    [Fact]
    public void EightPagesCostTheLibraryNoMoreThanThree()
    {
        // The pages are one segmented row over the canvas, scrolling
        // sideways however many there are, so the left column's
        // arithmetic has no page term in it at all.
        Assert.True(WindowLayout.EditorSearchHeight <= 48);
        Assert.True(WindowLayout.EditorCategoryRowHeight <= 40);
    }

    private const string Metrics = """
        # HELP lhm_cpu_temperature_celsius CPU temperature
        lhm_cpu_temperature_celsius {"sensorName"="CPU Core #1","hardwareName"="Intel","hardwareId"="/intelcpu/0","sensorId"="/intelcpu/0/temperature/0"} 52
        lhm_cpu_temperature_celsius {"sensorName"="CPU Package","hardwareName"="Intel","hardwareId"="/intelcpu/0","sensorId"="/intelcpu/0/temperature/4"} 55.5
        lhm_cpu_temperature_celsius {"sensorName"="CPU Core #1 Distance to TjMax","hardwareName"="Intel","hardwareId"="/intelcpu/0","sensorId"="/intelcpu/0/temperature/9"} 48
        lhm_gpu_temperature_celsius {"sensorName"="GPU Core","hardwareId"="/gpu-nvidia/0","sensorId"="/gpu-nvidia/0/temperature/0"} 61
        lhm_cpu_load_percent {"sensorName"="CPU Total","hardwareId"="/intelcpu/0","sensorId"="/intelcpu/0/load/0"} 12.5
        not a metric at all
        lhm_cpu_temperature_celsius {"sensorName"="Broken"} warm
        """;

    [Fact]
    public void TheWebServersMetricsGiveThePackage()
    {
        var sensors = LibreHardwareMonitorMetrics.Parse(Metrics);
        Assert.Equal(3, sensors.Count);
        Assert.Equal(55.5, CpuTemperatureSelection.Select(sensors));
    }

    [Fact]
    public void TimestampedHistoryKeepsTheLatestSample()
    {
        // Some releases list a sensor's recent history with a
        // millisecond stamp after the value; the newest speaks,
        // whatever order the lines arrive in.
        var sensors = LibreHardwareMonitorMetrics.Parse("""
            lhm_cpu_temperature_celsius {"sensorName"="Core (Tctl/Tdie)","hardwareId"="/amdcpu/0","sensorId"="/amdcpu/0/temperature/2"} 61.5 1700000005000
            lhm_cpu_temperature_celsius {"sensorName"="Core (Tctl/Tdie)","hardwareId"="/amdcpu/0","sensorId"="/amdcpu/0/temperature/2"} 59 1700000001000
            lhm_cpu_temperature_celsius {"sensorName"="CPU Core #1","hardwareId"="/amdcpu/0","sensorId"="/amdcpu/0/temperature/0"} 57 1700000005000
            """);
        Assert.Equal(2, sensors.Count);
        Assert.Equal(61.5, CpuTemperatureSelection.Select(sensors));
    }

    [Fact]
    public void LimitsAndDistancesNeverSpeakInEitherRoute()
    {
        // WMI-shaped sensors: a fixed limit and a distance beside no
        // live sensor is unavailable, not a plausible-looking number;
        // beside cores, the hottest core speaks.
        HardwareTemperatureSensor Sensor(string name, double value) =>
            new(name, "/intelcpu/0/temperature/0", "/intelcpu/0", value);
        Assert.Null(CpuTemperatureSelection.Select(
            [Sensor("CPU Package", 100) with { Name = "TjMax" },
             Sensor("CPU Core #1 Distance to TjMax", 40),
             Sensor("Critical Temperature", 100)]));
        Assert.Equal(58, CpuTemperatureSelection.Select(
            [Sensor("CPU Core #1", 55), Sensor("CPU Core #2", 58),
             Sensor("Temperature Limit", 100)]));
        Assert.Empty(LibreHardwareMonitorMetrics.Parse(string.Empty));
        Assert.Empty(LibreHardwareMonitorMetrics.Parse("<html>not metrics</html>"));
    }

    [Fact]
    public void CanvasSelectionMeansTheTileUnderTheClick()
    {
        var page = new PageLayout(
        [
            new PanelTile("cpu", TileKind.Cpu, new GridRect(0, 0, 16, 12)),
            new PanelTile("clock", TileKind.Clock, new GridRect(16, 0, 16, 12)),
            new PanelTile("note", TileKind.Note, new GridRect(40, 16, 8, 8)),
        ]);
        Assert.Equal("cpu", EditorSelection.TileAt(page, 0, 0)?.Id);
        Assert.Equal("cpu", EditorSelection.TileAt(page, 15.99, 11.99)?.Id);
        // A shared border belongs to one tile only.
        Assert.Equal("clock", EditorSelection.TileAt(page, 16, 6)?.Id);
        Assert.Equal("note", EditorSelection.TileAt(page, 47.5, 23.5)?.Id);
        // Empty cells, outside the grid and nonsense deselect.
        Assert.Null(EditorSelection.TileAt(page, 8, 18));
        Assert.Null(EditorSelection.TileAt(page, -1, 6));
        Assert.Null(EditorSelection.TileAt(page, 48, 20));
        Assert.Null(EditorSelection.TileAt(page, double.NaN, 6));
    }

    [Fact]
    public void OverlappingTilesSelectTheOneDrawnLast()
    {
        var page = new PageLayout(
        [
            new PanelTile("under", TileKind.Cpu, new GridRect(0, 0, 24, 24)),
            new PanelTile("over", TileKind.Clock, new GridRect(8, 8, 8, 8)),
        ]);
        Assert.Equal("over", EditorSelection.TileAt(page, 10, 10)?.Id);
        Assert.Equal("under", EditorSelection.TileAt(page, 2, 2)?.Id);
    }
}
