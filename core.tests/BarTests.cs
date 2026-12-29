using static FramePlayer.Core.Tests.T;
using I = FramePlayer.Core.BarItem;
using P = FramePlayer.Core.BarPart;

namespace FramePlayer.Core.Tests;

internal static class BarTests
{
    public static void Run()
    {
        string Show(BarLayout l) => $"{string.Join(" ", l.Left)} | {string.Join(" ", l.Centre)} | {string.Join(" ", l.Right)}";
        var allOn = new BarParts(true, true, true, true);
        const string play = "Previous PlayPause Next";

        Test("bar: the switches; frame stamp is off by default", () =>
        {
            Equal(new BarParts(FrameScrubbing: true, FrameStamp: false, PanAndZoom: true, ClipOptions: true), BarParts.Default);
            foreach (P part in Enum.GetValues<P>())
            {
                Equal((true, false), (allOn[part], allOn.With(part, false)[part]), part.ToString());
                Equal(allOn, allOn.With(part, false).With(part, true));
                Equal(3, Enum.GetValues<P>().Count(other => allOn.With(part, false)[other]));
            }
        });
        Test("bar: everything on is the order of SPEC V3", () =>
        {
            Equal($"Volume FrameStamp | Repeat {play} LoopRange SaveClip | SaveFrame Like Rotate ResetPan ResetZoom Fullscreen More", Show(BarLayout.For(allOn)));
            Same(Enum.GetValues<I>(), BarLayout.For(allOn).All);
        });
        Test("bar: the default bar has no frame stamp", () =>
            Equal($"Volume | Repeat {play} LoopRange SaveClip | SaveFrame Like Rotate ResetPan ResetZoom Fullscreen More", Show(BarLayout.For(BarParts.Default))));
        Test("bar: parts switched off leave; the rest closes up", () =>
        {
            Equal($"Volume FrameStamp | Repeat {play} LoopRange SaveClip | SaveFrame Like Rotate Fullscreen More", Show(BarLayout.For(allOn with { PanAndZoom = false })));
            Equal($"Volume FrameStamp | Repeat {play} | SaveFrame Like Rotate ResetPan ResetZoom Fullscreen More", Show(BarLayout.For(allOn with { ClipOptions = false })));
            Equal($"Volume | Repeat {play} LoopRange SaveClip | SaveFrame Like Rotate ResetPan ResetZoom Fullscreen More", Show(BarLayout.For(allOn with { FrameStamp = false })));
            Equal($"Volume | Repeat {play} LoopRange SaveClip | SaveFrame Like Rotate ResetPan ResetZoom Fullscreen More", Show(BarLayout.For(allOn with { FrameScrubbing = false })),
                "no frame scrubbing: no frame stamp either");
            Equal($"Volume | Repeat {play} | SaveFrame Like Rotate Fullscreen More", Show(BarLayout.For(new BarParts(false, false, false, false))));
        });
        Test("bar: whatever the switches, volume is first, More is last and the play group is in the centre zone after Repeat", () =>
        {
            for (int bits = 0; bits < 16; bits++)
            {
                var layout = BarLayout.For(new BarParts((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0));
                Equal((I.Volume, I.More), (layout.Left[0], layout.Right[^1]));
                Same([I.Repeat, I.Previous, I.PlayPause, I.Next], layout.Centre.Take(4));
                Same(layout.All.Order(), layout.All);
                Equal(layout.All.Count(), layout.All.Distinct().Count());
            }
        });
        Test("bar: the frame stamp's switch needs frame scrubbing", () =>
        {
            var noScrub = allOn with { FrameScrubbing = false };
            Equal((true, true, false, true, true), (allOn.CanSwitch(P.FrameStamp), allOn.ShowsFrameStamp, noScrub.CanSwitch(P.FrameStamp), noScrub[P.FrameStamp], noScrub.CanSwitch(P.FrameScrubbing)));
            Equal((false, false), (noScrub.ShowsFrameStamp, BarParts.Default.ShowsFrameStamp));
        });
        Test("bar preview: nothing hovered is the bar as it is", () =>
        {
            var preview = BarLayout.Preview(BarParts.Default, null);
            Equal((Show(BarLayout.For(BarParts.Default)), 0, BarTint.None), (Show(preview.Layout), preview.Tinted.Count, preview.Tint));
        });
        Test("bar preview: hovering a part that is on tints what would go in red", () =>
        {
            foreach (var (part, items) in new (P, I[])[] { (P.PanAndZoom, [I.ResetPan, I.ResetZoom]), (P.ClipOptions, [I.LoopRange, I.SaveClip]), (P.FrameStamp, [I.FrameStamp]), (P.FrameScrubbing, [I.FrameStamp]) })
            {
                var preview = BarLayout.Preview(allOn, part);
                Equal((Show(BarLayout.For(allOn)), BarTint.Removed), (Show(preview.Layout), preview.Tint), part.ToString());
                Same(items, preview.Tinted);
            }
        });
        Test("bar preview: hovering a part that is off shows the bar with it, the new buttons in green", () =>
        {
            foreach (var (part, items) in new (P, I[])[] { (P.PanAndZoom, [I.ResetPan, I.ResetZoom]), (P.ClipOptions, [I.LoopRange, I.SaveClip]), (P.FrameStamp, [I.FrameStamp]), (P.FrameScrubbing, [I.FrameStamp]) })
            {
                var preview = BarLayout.Preview(allOn.With(part, false), part);
                Equal((Show(BarLayout.For(allOn)), BarTint.Added), (Show(preview.Layout), preview.Tint), part.ToString());
                Same(items, preview.Tinted);
            }
            var none = new BarParts(false, false, false, false);
            var clips = BarLayout.Preview(none, P.ClipOptions);
            Equal($"Volume | Repeat {play} LoopRange SaveClip | SaveFrame Like Rotate Fullscreen More", Show(clips.Layout));
        });
        Test("bar preview: frame scrubbing while the frame stamp's own switch is off changes no button", () =>
        {
            foreach (var parts in new[] { BarParts.Default, BarParts.Default with { FrameScrubbing = false } })
            {
                var preview = BarLayout.Preview(parts, P.FrameScrubbing);
                Equal((Show(BarLayout.For(parts)), 0, BarTint.None), (Show(preview.Layout), preview.Tinted.Count, preview.Tint));
            }
        });
        Test("bar preview: the greyed-out frame stamp switch shows nothing", () =>
        {
            foreach (bool stamp in new[] { true, false })
            {
                var parts = new BarParts(false, stamp, true, true);
                var preview = BarLayout.Preview(parts, P.FrameStamp);
                Equal((Show(BarLayout.For(parts)), 0, BarTint.None), (Show(preview.Layout), preview.Tinted.Count, preview.Tint));
            }
        });
        Test("bar: zones and groups of DESIGN.md 4.5; an item can be added at its place", () =>
        {
            Same([BarGroup.Volume, BarGroup.Stamp, BarGroup.Repeat, BarGroup.Play, BarGroup.Play, BarGroup.Play, BarGroup.Clip, BarGroup.Clip,
                  BarGroup.Save, BarGroup.Save, BarGroup.View, BarGroup.View, BarGroup.View, BarGroup.View, BarGroup.More], Enum.GetValues<I>().Select(BarLayout.GroupOf));
            var typing = BarLayout.For(BarParts.Default).With(I.FrameStamp);
            Equal(Show(BarLayout.For(BarParts.Default with { FrameStamp = true })), Show(typing));
            True(typing.Has(I.FrameStamp) && !BarLayout.For(BarParts.Default).Has(I.FrameStamp) && ReferenceEquals(typing, typing.With(I.FrameStamp)), "With adds once");
        });

        string Where(BarPlacement p) => string.Join(" ", p.Slots.Select(s => FormattableString.Invariant($"{s.Item}@{s.X}+{s.Width}")));
        Test("bar placement: everything on at 1280, exactly as DESIGN.md 4.5 and 4.6 say", () =>
        {
            var p = BarLayout.For(allOn).Place(1280);
            Equal("Volume@12+124 FrameStamp@148+102 Repeat@544+32 Previous@588+32 PlayPause@624+32 Next@660+32 LoopRange@704+32 SaveClip@740+32 "
                + "SaveFrame@1004+32 Like@1040+32 Rotate@1084+32 ResetPan@1120+32 ResetZoom@1156+32 Fullscreen@1192+32 More@1236+32", Where(p));
            Equal((true, false, 0, 1280.0), (p.ShowsVolumeSlider, p.ShowsTotal, p.Dropped.Count, p.Width));
            Equal((640.0, 656.0, null), (p[I.PlayPause]!.Value.Centre, p[I.PlayPause]!.Value.Right, BarLayout.For(BarParts.Default).Place(1280)[I.FrameStamp]));
        });
        Test("bar placement: the total widens the stamp box when there is room, also for a video over an hour", () =>
        {
            var p = BarLayout.For(allOn).Place(1280, total: 90);
            Equal((true, 192.0), (p.ShowsTotal, p[I.FrameStamp]!.Value.Width));
            Equal(false, BarLayout.For(BarParts.Default).Place(1280, total: 90).ShowsTotal, "no stamp, no total");
            Equal(218.0, BarLayout.For(allOn).Place(1280, BarMetrics.StampBoxWithHours, 90)[I.FrameStamp]!.Value.Width);
        });
        Test("bar placement: at every width and in all 16 setups the rule holds", () =>
        {
            foreach (double stampBox in new[] { BarMetrics.StampBox, BarMetrics.StampBoxWithHours })
                for (int bits = 0; bits < 16; bits++)
                {
                    var parts = new BarParts((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0);
                    var layout = BarLayout.For(parts);
                    for (double w = BarMetrics.MinWidth; w <= 2000; w += w < 1000 ? 0.5 : 7)
                    {
                        var p = layout.Place(w, stampBox, 90);
                        string at = $"{parts} at {w}";
                        var s = p.Slots;
                        Equal(w / 2, p[I.PlayPause]!.Value.Centre, at + ": Play/Pause dead centre");
                        Equal((w / 2 - 52, w / 2 + 20, w / 2 - 96), (p[I.Previous]!.Value.X, p[I.Next]!.Value.X, p[I.Repeat]!.Value.X), at);
                        Equal((12.0, w - 12), (s[0].X, s[^1].Right), at + ": volume at the left edge, More at the right edge");
                        Equal((I.Volume, I.More), (s[0].Item, s[^1].Item), at);
                        True(s.Select(x => x.Item).Order().SequenceEqual(s.Select(x => x.Item)), at + ": in order");
                        True(layout.All.Except(p.Dropped).SequenceEqual(s.Select(x => x.Item)), at + ": everything not dropped is there");
                        for (int i = 1; i < s.Count; i++)
                        {
                            double space = s[i].X - s[i - 1].Right;
                            bool sameGroup = BarLayout.GroupOf(s[i].Item) == BarLayout.GroupOf(s[i - 1].Item);
                            bool zoneEdge = s[i].Item is I.Repeat or I.SaveFrame;
                            // 4 inside a group, 12 between groups, and the only free space is between the zones.
                            True(sameGroup ? space == 4 : zoneEdge ? space >= 12 : space == 12, $"{at}: {space} between {s[i - 1].Item} and {s[i].Item}");
                        }
                        if (parts.ClipOptions) Equal((w / 2 + 64, w / 2 + 100), (p[I.LoopRange]!.Value.X, p[I.SaveClip]!.Value.X), at);
                        // What is dropped is dropped in order, and only when it has to be.
                        var dropped = p.Dropped;
                        True(dropped.Count == 0 || dropped.SequenceEqual([I.ResetPan, I.ResetZoom]) || dropped.SequenceEqual([I.ResetPan, I.ResetZoom, I.Rotate]) || (!parts.PanAndZoom && dropped.SequenceEqual([I.Rotate])),
                            $"{at}: dropped {string.Join(" ", dropped)}");
                        True(!(p.ShowsTotal && !p.ShowsVolumeSlider), at + ": the total goes before the slider");
                        True(!p.ShowsTotal || parts.ShowsFrameStamp, at);
                    }
                }
        });
        Test("bar placement: the widths at which buttons drop (DESIGN.md 4.6)", () =>
        {
            string Dropped(BarParts parts, double w) => string.Join(" ", BarLayout.For(parts).Place(w, total: 88.5).Dropped);
            Equal(("", "ResetPan ResetZoom", "ResetPan ResetZoom", "ResetPan ResetZoom Rotate", "ResetPan ResetZoom Rotate"),
                (Dropped(BarParts.Default, 840), Dropped(BarParts.Default, 839.5), Dropped(BarParts.Default, 696), Dropped(BarParts.Default, 695.5), Dropped(BarParts.Default, 624)));
            var noZoom = BarParts.Default with { PanAndZoom = false };
            Equal(("", "Rotate", "Rotate"), (Dropped(noZoom, 696), Dropped(noZoom, 695.5), Dropped(noZoom, 624)));
            Equal(("", ""), (Dropped(BarParts.Default with { ClipOptions = false }, 680), Dropped(new BarParts(true, true, false, false), 624)));

            (bool Slider, bool Total) Left(double w, double stampBox = BarMetrics.StampBox)
            {
                var p = BarLayout.For(allOn).Place(w, stampBox, 88.5);
                return (p.ShowsVolumeSlider, p.ShowsTotal);
            }
            Equal(((true, true), (true, false), (true, false), (false, false), (false, false)), (Left(893), Left(892.5), Left(716), Left(715.5), Left(624)));
            Equal(((true, false), (false, false)), (Left(768, BarMetrics.StampBoxWithHours), Left(767.5, BarMetrics.StampBoxWithHours)));
            var narrow = BarLayout.For(allOn).Place(624, BarMetrics.StampBoxWithHours, 88.5);
            Equal("Volume@12+32 FrameStamp@56+128 Repeat@216+32 Previous@260+32 PlayPause@296+32 Next@332+32 LoopRange@376+32 SaveClip@412+32 SaveFrame@456+32 Like@492+32 Fullscreen@536+32 More@580+32", Where(narrow));
            True(BarLayout.For(BarParts.Default).Place(624).ShowsVolumeSlider, "without the stamp the slider always fits");
        });

        Test("bar: keys of a part that is off do nothing", () =>
        {
            var none = new BarParts(false, false, false, false);
            Same([PlayerAction.NextFrame, PlayerAction.PreviousFrame, PlayerAction.ResetPan, PlayerAction.ResetZoom,
                  PlayerAction.ResetPanAndZoom, PlayerAction.LoopRange, PlayerAction.LoopStart, PlayerAction.LoopEnd, PlayerAction.SaveClip],
                Enum.GetValues<PlayerAction>().Where(a => !none.Allows(a)));
            True(Enum.GetValues<PlayerAction>().All(allOn.Allows) && Enum.GetValues<PlayerAction>().All(BarParts.Default.Allows), "all on: everything works; the stamp switch stops no key");
            Same([PlayerAction.NextFrame, PlayerAction.PreviousFrame], Enum.GetValues<PlayerAction>().Where(a => !(allOn with { FrameScrubbing = false }).Allows(a)));
            Same([PlayerAction.ResetPan, PlayerAction.ResetZoom, PlayerAction.ResetPanAndZoom], Enum.GetValues<PlayerAction>().Where(a => !(allOn with { PanAndZoom = false }).Allows(a)));
        });
    }
}
