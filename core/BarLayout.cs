namespace FramePlayer.Core;

/// <summary>The four switches of Settings → Appearance → Control bar setup.</summary>
public enum BarPart { FrameScrubbing, FrameStamp, PanAndZoom, ClipOptions }

/// <summary>Which parts of the controls bar are switched on. Frame stamp is off by default, the others on.</summary>
public readonly record struct BarParts(bool FrameScrubbing, bool FrameStamp, bool PanAndZoom, bool ClipOptions)
{
    public static BarParts Default => new(true, false, true, true);

    /// <summary>The switch as the user left it. The frame stamp's own switch stays as it was while frame scrubbing is off.</summary>
    public bool this[BarPart part] => part switch
    {
        BarPart.FrameScrubbing => FrameScrubbing,
        BarPart.FrameStamp => FrameStamp,
        BarPart.PanAndZoom => PanAndZoom,
        _ => ClipOptions,
    };

    public BarParts With(BarPart part, bool on) => part switch
    {
        BarPart.FrameScrubbing => this with { FrameScrubbing = on },
        BarPart.FrameStamp => this with { FrameStamp = on },
        BarPart.PanAndZoom => this with { PanAndZoom = on },
        _ => this with { ClipOptions = on },
    };

    /// <summary>False greys the switch out: the frame stamp is only available while frame scrubbing is on.</summary>
    public bool CanSwitch(BarPart part) => part != BarPart.FrameStamp || FrameScrubbing;

    /// <summary>Whether the frame stamp is on the bar: both its own switch and frame scrubbing are on.</summary>
    public bool ShowsFrameStamp => FrameScrubbing && FrameStamp;

    /// <summary>False = the action's key and button do nothing because its part is switched off.</summary>
    public bool Allows(PlayerAction action) => action switch
    {
        PlayerAction.NextFrame or PlayerAction.PreviousFrame => FrameScrubbing,
        PlayerAction.ResetPan or PlayerAction.ResetZoom or PlayerAction.ResetPanAndZoom => PanAndZoom,
        PlayerAction.LoopRange or PlayerAction.LoopStart or PlayerAction.LoopEnd or PlayerAction.SaveClip => ClipOptions,
        _ => true,
    };
}

/// <summary>Everything that can stand in the button row of the controls bar, in the order it stands there.</summary>
public enum BarItem
{
    Volume, FrameStamp, Repeat, Previous, PlayPause, Next, LoopRange, SaveClip,
    SaveFrame, Like, Rotate, ResetPan, ResetZoom, Fullscreen, More,
}

/// <summary>The groups of the button row (DESIGN.md 4.5): buttons of one group are 4 apart, groups 12.</summary>
public enum BarGroup { Volume, Stamp, Repeat, Play, Clip, Save, View, More }

public enum BarTint
{
    None,
    /// <summary>Danger red: "this is what you would switch off".</summary>
    Removed,
    /// <summary>Success green: "this is what you would switch on".</summary>
    Added,
}

/// <summary>What the preview in Control bar setup draws: a layout, and which of its items are tinted.</summary>
public sealed record BarPreview(BarLayout Layout, IReadOnlyList<BarItem> Tinted, BarTint Tint);

/// <summary>The fixed sizes of the button row (DESIGN.md 4.5 and 4.6), in pixels at 100 % scaling.</summary>
public static class BarMetrics
{
    /// <summary>From the bar's edges to the first and last control; also the least clear space between two zones.</summary>
    public const double Padding = 12;
    public const double Button = 32, InGroup = 4, BetweenGroups = 12;
    /// <summary>The volume slider, which stands 4 right of the Mute button.</summary>
    public const double Slider = 88;
    /// <summary>The stamp box without the total: 102 for m00s00f000, 128 from one hour up.</summary>
    public const double StampBox = 102, StampBoxWithHours = 128;
    /// <summary>The narrowest bar: there, everything that is never dropped still fits in every setup.</summary>
    public const double MinWidth = 624;
}

/// <summary>Where one item stands in the button row: its left edge and its width.</summary>
public readonly record struct BarSlot(BarItem Item, double X, double Width)
{
    public double Right => X + Width;
    public double Centre => X + Width / 2;
}

/// <summary>
/// The button row laid out for one bar width: the items that are shown, from left to right, and what the narrow-bar
/// rule left out.
/// </summary>
/// <param name="ShowsVolumeSlider">False: only the Mute button stands for the volume.</param>
/// <param name="ShowsTotal">Whether the total stands beside the stamp.</param>
/// <param name="Dropped">Buttons the bar is too narrow for, in the order they were dropped.</param>
public sealed record BarPlacement(double Width, IReadOnlyList<BarSlot> Slots, bool ShowsVolumeSlider, bool ShowsTotal, IReadOnlyList<BarItem> Dropped)
{
    /// <summary>Null for an item that is not shown.</summary>
    public BarSlot? this[BarItem item]
    {
        get
        {
            foreach (var slot in Slots) if (slot.Item == item) return slot;
            return null;
        }
    }
}

/// <summary>
/// The button row of the controls bar, in order, in the three zones of DESIGN.md 4.5. Left starts at the left edge
/// (volume first), Right ends at the right edge (More last), Centre holds the play group, which is always exactly in
/// the middle of the bar, with Repeat before it and the clip buttons after it. The real bar and the preview both use
/// this, and both get their positions from Place.
/// </summary>
public sealed record BarLayout(IReadOnlyList<BarItem> Left, IReadOnlyList<BarItem> Centre, IReadOnlyList<BarItem> Right)
{
    /// <summary>The bar for these switches. Items of parts that are off are left out, the rest closes up.</summary>
    public static BarLayout For(BarParts parts) => Of(Enum.GetValues<BarItem>().Where(item => item switch
    {
        BarItem.FrameStamp => parts.ShowsFrameStamp,
        BarItem.ResetPan or BarItem.ResetZoom => parts.PanAndZoom,
        BarItem.LoopRange or BarItem.SaveClip => parts.ClipOptions,
        _ => true,
    }));

    /// <summary>
    /// The preview while a switch line is hovered or has the keyboard focus (null = none). Part on: today's bar with
    /// the items it would lose tinted red. Part off: the bar as it would be with the part on, the new items tinted green.
    /// </summary>
    public static BarPreview Preview(BarParts parts, BarPart? hovered)
    {
        var now = For(parts);
        if (hovered is not { } part || !parts.CanSwitch(part)) return new(now, [], BarTint.None);

        var other = For(parts.With(part, !parts[part]));
        var (smaller, bigger) = parts[part] ? (other, now) : (now, other);
        IReadOnlyList<BarItem> tinted = [.. bigger.All.Except(smaller.All)];
        return new(bigger, tinted, tinted.Count == 0 ? BarTint.None : parts[part] ? BarTint.Removed : BarTint.Added);
    }

    /// <summary>All items from left to right.</summary>
    public IEnumerable<BarItem> All => Left.Concat(Centre).Concat(Right);

    public bool Has(BarItem item) => All.Contains(item);

    /// <summary>The same bar with one more item, at its place: the stamp while a position is typed.</summary>
    public BarLayout With(BarItem item) => Has(item) ? this : Of(All.Append(item).Order());

    public static BarGroup GroupOf(BarItem item) => item switch
    {
        BarItem.Volume => BarGroup.Volume,
        BarItem.FrameStamp => BarGroup.Stamp,
        BarItem.Repeat => BarGroup.Repeat,
        BarItem.Previous or BarItem.PlayPause or BarItem.Next => BarGroup.Play,
        BarItem.LoopRange or BarItem.SaveClip => BarGroup.Clip,
        BarItem.SaveFrame or BarItem.Like => BarGroup.Save,
        BarItem.More => BarGroup.More,
        _ => BarGroup.View,
    };

    private static BarLayout Of(IEnumerable<BarItem> items)
    {
        var shown = items.ToList();
        return new(
            [.. shown.Where(i => GroupOf(i) <= BarGroup.Stamp)],
            [.. shown.Where(i => GroupOf(i) is >= BarGroup.Repeat and <= BarGroup.Clip)],
            [.. shown.Where(i => GroupOf(i) >= BarGroup.Save)]);
    }

    /// <summary>
    /// The layout rule of DESIGN.md 4.6, for the real bar and the preview alike. The centre of Play/Pause is at
    /// width / 2; Repeat is 12 left of the play group, the clip buttons 12 right of it; the left zone is packed from
    /// 12, the right zone up to width − 12; what is not there takes no room and no gap. A bar too narrow for all of
    /// it drops, on the right, Reset pan and Reset zoom together and then Rotate; on the left, the total beside the
    /// stamp and then the volume slider. Nothing else is dropped: from MinWidth up the rest always fits.
    /// </summary>
    /// <param name="width">The width of the bar.</param>
    /// <param name="stampBox">The stamp box without the total.</param>
    /// <param name="total">What the total adds to the stamp box (its gap and its text); 0 = there is none to show.</param>
    public BarPlacement Place(double width, double stampBox = BarMetrics.StampBox, double total = 0)
    {
        const double pad = BarMetrics.Padding, gap = BarMetrics.BetweenGroups, button = BarMetrics.Button;
        double half = width / 2, halfPlay = (3 * button + 2 * BarMetrics.InGroup) / 2;
        var items = All.ToList();
        var dropped = new List<BarItem>();
        bool stamp = items.Contains(BarItem.FrameStamp);
        bool showsTotal = stamp && total > 0, slider = true;

        double WidthOf(BarItem item) => item switch
        {
            BarItem.Volume => button + (slider ? BarMetrics.InGroup + BarMetrics.Slider : 0),
            BarItem.FrameStamp => stampBox + (showsTotal ? total : 0),
            _ => button,
        };
        // The groups that have something, each with its width, in order.
        List<(BarGroup Group, List<BarItem> Items, double Width)> Groups(Func<BarGroup, bool> which) =>
            [.. items.Where(i => which(GroupOf(i))).GroupBy(GroupOf)
                .Select(g => (g.Key, g.ToList(), g.Sum(WidthOf) + (g.Count() - 1) * BarMetrics.InGroup))];
        double Zone(Func<BarGroup, bool> which) => Groups(which) is { Count: > 0 } groups ? groups.Sum(g => g.Width) + (groups.Count - 1) * gap : 0;
        double Beside(BarGroup group) => Zone(g => g == group) is > 0 and var w ? w + gap : 0;
        double LeftNeed() => pad + Zone(g => g <= BarGroup.Stamp) + gap + Beside(BarGroup.Repeat) + halfPlay;
        double RightNeed() => halfPlay + Beside(BarGroup.Clip) + gap + Zone(g => g >= BarGroup.Save) + pad;
        void Drop(params BarItem[] those)
        {
            foreach (var item in those) if (items.Remove(item)) dropped.Add(item);
        }

        if (RightNeed() > half) Drop(BarItem.ResetPan, BarItem.ResetZoom);
        if (RightNeed() > half) Drop(BarItem.Rotate);
        if (LeftNeed() > half) showsTotal = false;
        if (LeftNeed() > half) slider = false;

        var slots = new List<BarSlot>();
        // Packs groups to the right from x, or to the left ending at x.
        void Pack(List<(BarGroup Group, List<BarItem> Items, double Width)> groups, double x, bool fromRight)
        {
            if (fromRight) x -= groups.Sum(g => g.Width) + Math.Max(groups.Count - 1, 0) * gap;
            foreach (var group in groups)
            {
                foreach (var item in group.Items)
                {
                    slots.Add(new(item, x, WidthOf(item)));
                    x += WidthOf(item) + BarMetrics.InGroup;
                }
                x += gap - BarMetrics.InGroup;
            }
        }
        Pack(Groups(g => g <= BarGroup.Stamp), pad, fromRight: false);
        Pack(Groups(g => g == BarGroup.Repeat), half - halfPlay - gap, fromRight: true);
        Pack(Groups(g => g == BarGroup.Play), half - halfPlay, fromRight: false);
        Pack(Groups(g => g == BarGroup.Clip), half + halfPlay + gap, fromRight: false);
        Pack(Groups(g => g >= BarGroup.Save), width - pad, fromRight: true);
        return new(width, slots, slider, showsTotal, dropped);
    }
}
