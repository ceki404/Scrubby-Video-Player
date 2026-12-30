using System.IO;
using System.Windows;
using System.Windows.Controls;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

internal enum FakeTest
{
    /// <summary>A clean size is found.</summary>
    Passes,
    /// <summary>Even the largest size tried had late steps.</summary>
    NoCleanSize,
    /// <summary>The test cannot finish.</summary>
    Fails,
}

/// <summary>
/// A made-up PC for Settings → Performance: a card with 10 GB, one with 4 GB, or one without memory of its own; with
/// or without an open video; a test that passes, finds no clean size or fails, and can be cancelled.
/// </summary>
internal sealed class FakePerformance : IPerformanceSource
{
    private static readonly (double Memory, string Cards)[] Common =
    [
        (4, "GTX 1650"), (6, "GTX 1660, RTX 2060"), (8, "RTX 3070, RTX 4060"), (10, "RTX 3080"),
        (12, "RTX 3060, RTX 4070"), (16, "RTX 4080, RTX 5080"), (24, "RTX 3090, RTX 4090"), (32, "RTX 5090"),
    ];

    private TaskCompletionSource<PerformanceTestResult>? _pending;
    private IProgress<(double Share, string Label)>? _progress;
    private bool _hasVideo = true;

    private FakePerformance(string name, double? memory) => (CardName, CardMemoryGb) = (name, memory);

    public static FakePerformance Card10() => new("NVIDIA GeForce RTX 3080", 10);
    public static FakePerformance Card4() => new("NVIDIA GeForce GTX 1650", 4);
    public static FakePerformance Odd() => new("AMD Radeon RX 7900 XT with a name that goes on and on", 20);
    public static FakePerformance Shared() => new("Intel UHD Graphics 770", null);

    public string? CardName { get; }
    public double? CardMemoryGb { get; }
    public bool HasVideo { get => _hasVideo; set { _hasVideo = value; Changed?.Invoke(this, EventArgs.Empty); } }
    public FakeTest Outcome { get; set; }
    /// <summary>The test waits for Report and Finish instead of running by the clock.</summary>
    public bool Manual { get; set; }
    public int StepMs { get; set; } = 450;
    public List<double> Applied { get; } = [];
    public int Runs { get; private set; }
    public bool IsRunning => _pending is { Task.IsCompleted: false };
    public bool WasCancelled { get; private set; }

    public event EventHandler? Changed;

    /// <summary>The one rule behind the default, the safe limit and the chart: 40 % and 60 % of the memory, in halves of a GB.</summary>
    private static double Suggested(double memory) => Math.Max(Math.Floor(memory * 0.4 * 2) / 2, 0.5);
    private static double Safe(double memory) => Math.Max(Math.Floor(memory * 0.6 * 2) / 2, 0.5);
    /// <summary>A card without memory of its own counts as one with 4 GB of the PC's, of which a quarter is suggested.</summary>
    private double Memory => CardMemoryGb ?? 4;

    public PerformanceRange Range => CardMemoryGb is { } memory
        ? new(0.5, Math.Floor(memory * 2) / 2, 0.25, Safe(memory), Suggested(memory))
        : new(0.5, 4, 0.25, 2, 1);

    public PerformanceHolds Holds(double gb)
    {
        int frames = (int)(gb * 43);
        return new(frames, frames / 60.0, (int)(gb * 345), HasVideo ? frames / 2 : null, HasVideo ? frames / 2 / 120.0 : null);
    }

    public IReadOnlyList<PerformanceChartRow> Chart
    {
        get
        {
            var rows = Common.Select(c => new PerformanceChartRow(c.Memory, c.Cards, Suggested(c.Memory), Safe(c.Memory), c.Memory == CardMemoryGb)).ToList();
            if (CardMemoryGb is { } own && !rows.Any(r => r.IsThisPc))
                rows.Insert(rows.FindLastIndex(r => r.MemoryGb < own) + 1, new(own, "", Suggested(own), Safe(own), true));
            return rows;
        }
    }

    public async Task<PerformanceTestResult> RunTest(IProgress<(double Share, string Label)> progress, CancellationToken cancel)
    {
        Runs++;
        WasCancelled = false;
        cancel.Register(() => WasCancelled = true);
        if (Manual)
        {
            _progress = progress;
            _pending = new TaskCompletionSource<PerformanceTestResult>();
            cancel.Register(() => _pending.TrySetCanceled());
            return await _pending.Task;
        }
        double[] sizes = [.. new[] { 1, 2, 4, Safe(Memory) }.Where(s => s <= Range.Max).Distinct()];
        for (int i = 0; i < sizes.Length; i++)
        {
            for (int part = 0; part < 5; part++)
            {
                progress.Report(((i + part / 5.0) / sizes.Length, $"Testing a {Gb(sizes[i])} buffer"));
                await Task.Delay(StepMs / 5, cancel);
            }
        }
        return Result();
    }

    /// <summary>Manual test: shows progress.</summary>
    public void Report(double share, double gb) => _progress?.Report((share, $"Testing a {Gb(gb)} buffer"));
    /// <summary>Manual test: ends it with the outcome chosen.</summary>
    public void Finish() => _pending?.TrySetResult(Result());
    /// <summary>Manual test: another video opened.</summary>
    public void EndAsCancelled() => _pending?.TrySetCanceled();

    public void Apply(double gb) => Applied.Add(gb);

    private PerformanceTestResult Result() => Outcome switch
    {
        FakeTest.Passes => new(Safe(Memory), 0, 2400, 205, Memory - Safe(Memory) - 0.9),
        FakeTest.NoCleanSize => new(Safe(Memory), 37, 2400, 61.4, Memory - Safe(Memory) - 0.9),
        _ => new(0, 0, 0, 0, 0, "The video could not be decoded at this size."),
    };

    private static string Gb(double gb) => gb.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "\u00A0GB";
}

/// <summary>
/// Stands in for the real controls bar in the preview card of Control bar setup: every item of the layout as a
/// labelled box, tinted red or green as the preview says.
/// </summary>
internal sealed class BarPreviewStandIn : Border
{
    private readonly DockPanel _groups = new() { Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0) };

    public BarPreviewStandIn()
    {
        Height = 96; // 74 in the card, drawn at 680 / 880
        SetResourceReference(BackgroundProperty, "bg");
        Child = _groups;
    }

    /// <summary>The labels shown, left to right, a tinted one marked "-" (would be removed) or "+" (would be added).</summary>
    public IReadOnlyList<string> Shown { get; private set; } = [];

    public void Show(BarPreview preview)
    {
        _groups.Children.Clear();
        var shown = new List<string>();
        // Left and right at the ends, the centre in what is left between them.
        foreach (var (items, dock) in new[] { (preview.Layout.Left, (Dock?)Dock.Left), (preview.Layout.Right, Dock.Right), (preview.Layout.Centre, null) })
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (dock is { } side) DockPanel.SetDock(group, side);
            var labels = new List<string>();
            foreach (var item in items)
            {
                bool tinted = preview.Tinted.Contains(item);
                string colour = !tinted ? "text-muted" : preview.Tint == BarTint.Removed ? "danger" : "success";
                var label = Pages.Text(Label(item), "caption", colour);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                var box = new Border { MinWidth = 32, Height = 32, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(2, 0, 2, 0), CornerRadius = Metrics.RadiusMd, Child = label };
                box.SetResourceReference(BackgroundProperty, tinted ? colour + "-tint" : "block");
                group.Children.Add(box);
                labels.Add((!tinted ? "" : preview.Tint == BarTint.Removed ? "-" : "+") + Label(item));
            }
            _groups.Children.Add(group);
            if (dock == Dock.Left) shown.InsertRange(0, labels); else if (dock == Dock.Right) shown.AddRange(labels); else shown.InsertRange(preview.Layout.Left.Count, labels);
        }
        Shown = shown;
    }

    private static string Label(BarItem item) => item switch
    {
        BarItem.FrameStamp => "Stamp",
        BarItem.PlayPause => "Play",
        BarItem.LoopRange => "Loop",
        BarItem.SaveClip => "Clip",
        BarItem.SaveFrame => "Frame",
        BarItem.ResetPan => "Pan",
        BarItem.ResetZoom => "Zoom",
        BarItem.Fullscreen => "Full",
        _ => item.ToString(),
    };
}

/// <summary>The settings window as the gallery, the checks and the pictures open it: with a made-up PC and the stand-in bar.</summary>
internal sealed record SettingsDemo(SettingsWindow Window, SettingsStore Settings, KeyBindings Keys, FakePerformance Pc, BarPreviewStandIn Bar, WorkspaceStore Workspaces)
{
    /// <summary>Folders the fake dialogs hand out and get; the checks read them.</summary>
    public string? NextFolder { get; set; }
    public List<string> ShownFolders { get; } = [];
    public List<string?> DialogsStartedIn { get; } = [];

    /// <param name="onScreen">Centred on its owner, as in the app; otherwise far outside the screen.</param>
    public static SettingsDemo Open(SettingsStore settings, KeyBindings keys, FakePerformance? pc = null, Window? owner = null, bool onScreen = false)
    {
        pc ??= FakePerformance.Card10();
        var bar = new BarPreviewStandIn();
        SettingsDemo? demo = null;
        var workspaces = new WorkspaceStore(Path.Combine(settings.Current.PicturesFolder, "..", "..", "workspaces"), settings); // in the store's own temporary folder
        var window = new SettingsWindow(settings, keys, start => { demo!.DialogsStartedIn.Add(start); return demo.NextFolder; }, folder => demo!.ShownFolders.Add(folder), pc, workspaces)
        {
            Owner = owner, PlaceAt = onScreen ? null : new Point(-20000, -20000), BarPreviewElement = bar, MonitorHdr = MonitorHdr.On,
        };
        demo = new SettingsDemo(window, settings, keys, pc, bar, workspaces);
        window.Closed += (_, _) => workspaces.Dispose();
        window.BarPreviewChanged += (_, _) => bar.Show(window.BarPreview);
        bar.Show(window.BarPreview);
        window.Show();
        Drive.Pump();
        return demo;
    }

    /// <summary>A settings store of its own in a fresh folder, with the three save folders below it.</summary>
    public static SettingsStore NewStore(string folder)
    {
        Dummy.FreshFolder(folder);
        Directory.CreateDirectory(Path.Combine(folder, "Pictures"));
        Directory.CreateDirectory(Path.Combine(folder, "Videos"));
        return new SettingsStore(folder, Dummy.Folders(folder));
    }
}
