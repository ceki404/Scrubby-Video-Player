using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>What the monitor of the main window does with HDR: the status line "This monitor" in Playback.</summary>
public enum MonitorHdr
{
    /// <summary>"No HDR": the monitor cannot show it.</summary>
    None,
    /// <summary>"HDR is off": it can, but Windows has it switched off.</summary>
    Off,
    /// <summary>"HDR is on".</summary>
    On,
}

/// <summary>What the sections of the settings window share: the stores, the Windows dialogs, the engine's facts.</summary>
internal sealed class SettingsContext(SettingsStore settings, KeyBindings bindings, Func<string?, string?> chooseFolder, Action<string> showFolder, IPerformanceSource performance)
{
    public SettingsStore Settings { get; } = settings;
    public KeyBindings Bindings { get; } = bindings;
    /// <summary>Folder dialog: gets the current folder, returns the chosen one or null.</summary>
    public Func<string?, string?> ChooseFolder { get; } = chooseFolder;
    /// <summary>Opens a folder in File Explorer.</summary>
    public Action<string> ShowFolder { get; } = showFolder;
    public IPerformanceSource Performance { get; } = performance;
    public MonitorHdr MonitorHdr { get; set; }
    /// <summary>Null = the window has no workspaces to set up.</summary>
    public WorkspaceStore? Workspaces { get; init; }
    /// <summary>Opens the page of the workspaces (set by the window).</summary>
    public Action OpenWorkspaces { get; set; } = () => { };
    /// <summary>Opens the Control bar setup page (set by the window).</summary>
    public Action OpenBarSetup { get; set; } = () => { };
}

/// <summary>The texts with numbers in them, written the way DESIGN.md 1.8 wants: a no-break space before a unit.</summary>
internal static class SettingsText
{
    private const string Nbsp = "\u00A0";
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    /// <summary>"4 GB", "4.25 GB": no trailing zeros.</summary>
    public static string Gb(double gb) => gb.ToString("0.##", Plain) + Nbsp + "GB";
    /// <summary>"1,380".</summary>
    public static string Count(long number) => number.ToString("N0", Plain);
    /// <summary>"2.9 s".</summary>
    public static string Seconds(double seconds) => seconds.ToString("0.#", Plain) + Nbsp + "s";
    /// <summary>"35 %".</summary>
    public static string Percent(double share) => Math.Round(Math.Clamp(share, 0, 1) * 100).ToString(Plain) + Nbsp + "%";
    /// <summary>"115 %", for a whole number of per cent.</summary>
    public static string Size(int percent) => percent.ToString(Plain) + Nbsp + "%";
    public static string OnOff(bool on) => on ? "On" : "Off";
    /// <summary>"Ctrl+S", or "None" for an action without a key.</summary>
    public static string Key(KeyCombo? key, string none = "None") => key?.ToString() ?? none;
    public static string Seconds(int seconds) => $"{seconds} seconds";
    public static string Theme(AppTheme theme) => theme == AppTheme.Light ? "Light" : "Dark";
    public static string AccentKey(Accent accent) => accent.ToString().ToLowerInvariant();
    public static string SaveMode(SaveMode mode) => mode == Core.SaveMode.Hdr ? "HDR" : mode.ToString();
    public static string Depth(StandardDepth depth) => depth == StandardDepth.Bits16 ? "16-bit" : "8-bit";
    public static string Label(TimelineLabel label) => label switch { TimelineLabel.FrameStamp => "Frame stamp", TimelineLabel.Time => "Time", _ => "Both" };
    public static string BarCount(BarParts parts) => $"{Enum.GetValues<BarPart>().Count(p => parts[p])} of 4 on";
    public static string TagColour(TagColour colour) => colour.ToString().ToLowerInvariant();
}

/// <summary>Where a search result leads: the element to bring into view, and how the ring is drawn on it.</summary>
/// <param name="Focus">The element takes the keyboard focus (a control); false for a line that only shows something.</param>
/// <param name="Inside">The ring is drawn inside the element (a row of a block) instead of around it.</param>
/// <param name="Radius">The element's own corner radius; a negative value means round.</param>
/// <param name="Ring">False for a text field, which draws its own ring whenever it has the focus.</param>
internal sealed record RevealTarget(FrameworkElement Element, bool Focus = true, bool Inside = false, double Radius = 8, bool Ring = true);

/// <summary>One section of the settings window: its groups, 24 apart. The window puts it into its scrolling column.</summary>
internal abstract class SectionView(SettingsSection section) : StackPanel
{
    public SettingsSection Section { get; } = section;

    /// <summary>A bar fixed under the scrolling column (Keyboard shortcuts); null = none.</summary>
    public virtual FrameworkElement? Footer => null;

    /// <summary>The settings, the open video or the monitor changed: show the current values.</summary>
    public virtual void Refresh() { }
    /// <summary>The line's control, for a search result that was opened.</summary>
    public virtual RevealTarget? Target(SettingLine line) => null;
    /// <summary>Another section was opened in its place.</summary>
    public virtual void OnLeft() { }
    public virtual void OnWindowActivated() { }
    public virtual void OnWindowDeactivated() { }
    /// <summary>The window closed: let go of everything.</summary>
    public virtual void OnClosed() { }

    protected T Add<T>(T group) where T : FrameworkElement
    {
        group.Margin = new Thickness(0, Children.Count == 0 ? 0 : Metrics.Space5, 0, 0);
        Children.Add(group);
        return group;
    }
}

internal static class SettingsParts
{
    public static TextBlock Text(string text, string style, string colour = "text")
    {
        var block = new TextBlock { Text = text };
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        block.SetResourceReference(TextBlock.ForegroundProperty, colour);
        return block;
    }

    /// <summary>A row with a switch at its right end; the switch is named after the row for screen readers.</summary>
    public static Row SwitchRow(string title, Switch toggle)
    {
        AutomationProperties.SetName(toggle, title);
        return new Row { Title = title, Trailing = toggle };
    }

    public static DropDown Choice<T>(string title, IEnumerable<(string Text, T Value)> items, Action<T> chosen)
    {
        var box = new DropDown { Title = title, Items = [.. items.Select(i => new DropDownItem(i.Text, i.Value))] };
        box.SelectionChanged += (_, _) => chosen((T)box.SelectedValue!);
        return box;
    }

    /// <summary>The value of a row as an exact number: "readout" style, right-aligned in a box as wide as its longest form.</summary>
    public static void Readout(Row row, string widest, string colour = "text")
    {
        row.Value ??= "";
        row.ValueElement.SetResourceReference(FrameworkElement.StyleProperty, "readout");
        row.ValueElement.SetResourceReference(TextBlock.ForegroundProperty, colour);
        row.ValueElement.TextAlignment = TextAlignment.Right;
        row.ValueElement.MinWidth = Math.Ceiling(Width(widest, "readout"));
    }

    /// <summary>How wide a text is in a text style.</summary>
    public static double Width(string text, string style) => Size(text, style).Width;

    /// <summary>The size of one line of text in a text style.</summary>
    public static Size Size(string text, string style)
    {
        var probe = new TextBlock { Text = text, Style = Theme.Style(style) };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize;
    }
}

/// <summary>
/// The ring on the control a search result led to (DESIGN.md 6.2). WPF draws its own ring only after keyboard input;
/// a result opened with the mouse gets this one, drawn the same way (2.2): 2 px in "focus", 2 away, or inside a row.
/// It goes with the next click or key press.
/// </summary>
internal sealed class RevealRing : Adorner
{
    private static readonly DependencyProperty LineProperty = DependencyProperty.Register("Line", typeof(Brush), typeof(RevealRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly RevealTarget _target;

    private RevealRing(RevealTarget target) : base(target.Element)
    {
        _target = target;
        IsHitTestVisible = false;
        SetResourceReference(LineProperty, "focus");
    }

    public FrameworkElement Element => _target.Element;

    public static RevealRing? Show(RevealTarget target)
    {
        if (AdornerLayer.GetAdornerLayer(target.Element) is not { } layer) return null;
        var ring = new RevealRing(target);
        layer.Add(ring);
        return ring;
    }

    public void Remove() => (Parent as AdornerLayer)?.Remove(this);

    protected override void OnRender(DrawingContext dc)
    {
        var box = new Rect(AdornedElement.RenderSize);
        double radius = _target.Radius;
        if (AdornedElement is Slider slider) // around the thumb
        {
            box = new Rect(slider.ThumbX - 8, box.Height / 2 - 8, 16, 16);
            radius = -1;
        }
        // The line's middle: 3 outside the control, or 3 inside the row.
        double grow = _target.Inside ? -3 : 3;
        box.Inflate(grow, grow);
        double corner = radius < 0 ? Math.Min(box.Width, box.Height) / 2 : _target.Inside ? Math.Max(radius - 3, 2) : radius + 3;
        dc.DrawRoundedRectangle(null, new Pen((Brush?)GetValue(LineProperty), Metrics.FocusRing), box, corner, corner);
    }
}
