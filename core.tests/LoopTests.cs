using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

/// <summary>The loop range (pure) and the file names of saved clips (real files).</summary>
internal static class LoopTests
{
    public static void Run()
    {
        (int, int, bool, bool) Is(LoopRange r) => (r.Start, r.End, r.IsOn, r.IsSet);

        Test("loop range: a new video has none", () =>
        {
            var none = LoopRange.None(100);
            Equal((0, 99, false, false), Is(none));
            Equal((100, 100), (none.FrameCount, none.Length));
            Equal(LoopRange.None(100), none);
            Equal((0, 0, 1), (LoopRange.None(0).Start, LoopRange.None(0).End, LoopRange.None(-5).FrameCount));
        });
        Test("loop range: the first switch-on runs from the current frame to the last frame", () =>
        {
            Equal((40, 99, true, true), Is(LoopRange.None(100).Toggle(40)));
            Equal((0, 99, true, true), Is(LoopRange.None(100).Toggle(-1)));
            Equal((98, 99, true, true), Is(LoopRange.None(100).Toggle(99)), "on the last frame: a range is at least two frames");
            Equal((98, 99, true, true), Is(LoopRange.None(100).Toggle(500)));
        });
        Test("loop range: off and on again keeps the range, wherever the video is by then", () =>
        {
            var range = LoopRange.None(100).Toggle(40).SetEnd(60);
            var off = range.Toggle(80);
            Equal((40, 60, false, true), Is(off));
            Equal((40, 60, true, true), Is(off.Toggle(5)));
        });
        Test("loop range: the start and end keys set that end and switch the range on", () =>
        {
            var range = LoopRange.None(100).Toggle(40).SetEnd(60);
            Equal((50, 60, true, true), Is(range.SetStart(50)));
            Equal((59, 60, true, true), Is(range.SetStart(59)));
            Equal((40, 45, true, true), Is(range.SetEnd(45)));
            Equal((40, 41, true, true), Is(range.SetEnd(41)));
            Equal((10, 60, true, true), Is(range.Toggle(0).SetStart(10)), "switched off: on again");
            Equal((40, 70, true, true), Is(range.Toggle(0).SetEnd(70)));
        });
        Test("loop range: start set at or after the end moves the end to the last frame; end set at or before the start moves the start to frame 0", () =>
        {
            var range = LoopRange.None(100).Toggle(40).SetEnd(60);
            Equal((60, 99, true, true), Is(range.SetStart(60)));
            Equal((70, 99, true, true), Is(range.SetStart(70)));
            Equal((0, 40, true, true), Is(range.SetEnd(40)));
            Equal((0, 30, true, true), Is(range.SetEnd(30)));
            Equal((98, 99, true, true), Is(range.SetStart(99)), "start on the last frame: the frame before it");
            Equal((98, 99, true, true), Is(range.SetStart(1000)));
            Equal((0, 1, true, true), Is(range.SetEnd(0)), "end on frame 0: frame 1");
            Equal((0, 1, true, true), Is(range.SetEnd(-1)));
        });
        Test("loop range: the start or end key on a video without a range", () =>
        {
            Equal((40, 99, true, true), Is(LoopRange.None(100).SetStart(40)));
            Equal((0, 40, true, true), Is(LoopRange.None(100).SetEnd(40)));
            Equal((98, 99, true, true), Is(LoopRange.None(100).SetStart(99)));
            Equal((0, 1, true, true), Is(LoopRange.None(100).SetEnd(0)));
        });
        Test("loop range: a dragged handle snaps to whole frames and stops one frame from the other handle and at the ends", () =>
        {
            var range = LoopRange.None(100).Toggle(40).SetEnd(60);
            Equal((45, 60), (range.DragStart(45.4).Start, range.DragStart(45.4).End));
            Equal(46, range.DragStart(45.5).Start);
            Equal(46, range.DragStart(46.49).Start);
            Equal((59, 60), (range.DragStart(75).Start, range.DragStart(75).End));
            Equal(59, range.DragStart(60).Start);
            Equal(0, range.DragStart(-20).Start);
            Equal(0, range.DragStart(double.NaN).Start);
            Equal((40, 52), (range.DragEnd(52.3).Start, range.DragEnd(52.3).End));
            Equal((40, 41), (range.DragEnd(12).Start, range.DragEnd(12).End));
            Equal(41, range.DragEnd(40).End);
            Equal(99, range.DragEnd(1e12).End);
            Equal(99, range.DragEnd(double.PositiveInfinity).End);
            Equal((true, false), (range.DragEnd(50).IsOn, range.Toggle(0).DragEnd(50).IsOn));
        });
        Test("loop range: it is never shorter than two frames, whatever is done to it", () =>
        {
            Equal(2, LoopRange.MinLength);
            var random = new Random(4);
            foreach (int count in new[] { 2, 3, 100 })
            {
                var range = LoopRange.None(count);
                for (int i = 0; i < 2000; i++)
                {
                    int frame = random.Next(-3, count + 3);
                    range = random.Next(5) switch { 0 => range.Toggle(frame), 1 => range.SetStart(frame), 2 => range.SetEnd(frame), 3 => range.DragStart(frame + random.NextDouble()), _ => range.DragEnd(frame - random.NextDouble()) };
                    True(range.Start >= 0 && range.End <= count - 1 && range.Length >= 2, $"{count}: {range.Start}..{range.End}");
                }
            }
        });
        Test("loop range: a video of one frame has the range of that frame", () =>
        {
            var one = LoopRange.None(1);
            Equal((0, 0, true, true), Is(one.Toggle(0)));
            Equal((0, 0, true, true), Is(one.SetStart(0)));
            Equal((0, 0, true, true), Is(one.SetEnd(0)));
            Equal((0, 0), (one.Toggle(0).DragStart(5).Start, one.Toggle(0).DragEnd(-5).End));
        });
        Test("loop range: playback goes from the end frame to the start frame; nothing else is special", () =>
        {
            var range = LoopRange.None(100).Toggle(40).SetEnd(60);
            Same([41, 51, 60, 40, 62, 100, 6], new[] { 40, 50, 59, 60, 61, 99, 5 }.Select(range.After));
            var off = range.Toggle(0);
            Same([60, 61, 100], new[] { 59, 60, 99 }.Select(off.After));
            Same([1, 100], new[] { 0, 99 }.Select(LoopRange.None(100).After));
            Equal((99, 98), (LoopRange.None(100).Toggle(99).After(98), LoopRange.None(100).Toggle(99).After(99)), "the shortest range plays its two frames in turn");
            Equal(21, range.Length);
            Same([false, true, true, true, false], new[] { 39, 40, 50, 60, 61 }.Select(range.Contains));
        });

        string folder = Path.Combine(Tmp, "clips", "deeper");
        var timeline = FrameTimeline.ConstantRate(1200, 120, 1);
        Test("clip name: video name, start and end stamp; creates the missing folder; then _2, _3", () =>
        {
            True(!Directory.Exists(folder), "folder missing at first");
            Equal(Path.Combine(folder, "IMG_4821_m00s10f100-m00s12f030.mp4"), ClipName.Reserve(folder, "IMG_4821.MOV", "m00s10f100", "m00s12f030").Path);
            Equal(Path.Combine(folder, "IMG_4821_m00s10f100-m00s12f030_2.mp4"), ClipName.Reserve(folder, "IMG_4821.MOV", "m00s10f100", "m00s12f030").Path);
            Equal(Path.Combine(folder, "IMG_4821_m00s10f100-m00s12f030_3.mp4"), ClipName.Reserve(folder, @"C:\clips\IMG_4821.MOV", "m00s10f100", "m00s12f030").Path);
        });
        Test("clip name: stamps come from the frames of the range", () =>
        {
            Equal("IMG_1_m00s01f005-m00s09f119.mp4", Path.GetFileName(ClipName.Reserve(folder, "IMG_1.mov", timeline, 125, 1199).Path));
            Equal("IMG_1_m00s00f000-m00s00f000.mp4", Path.GetFileName(ClipName.Reserve(folder, "IMG_1.mov", timeline, 0, 0).Path));
            var long1 = FrameTimeline.ConstantRate(3600 * 60 + 10, 60, 1);
            Equal("IMG_1_m59s59f059-h01m00s00f009.mp4", Path.GetFileName(ClipName.Reserve(folder, "IMG_1.mov", long1, 3600 * 60 - 1, 3600 * 60 + 9).Path));
        });
        Test("clip name: an existing clip is never touched", () =>
        {
            string old = NewFile(folder, "KEEP_m00s01f000-m00s02f000.mp4", "clip");
            Equal("KEEP_m00s01f000-m00s02f000_2.mp4", Path.GetFileName(ClipName.Reserve(folder, "KEEP.MOV", "m00s01f000", "m00s02f000").Path));
            Equal("clip", File.ReadAllText(old));
        });
        Test("clip name: 40 clips at the same moment get 40 different files", () =>
        {
            var paths = new string?[40];
            Parallel.For(0, paths.Length, i => paths[i] = ClipName.Reserve(folder, "RUSH.MOV", "m00s01f000", "m00s02f000").Path);
            True(paths.All(p => p != null && File.Exists(p)), "all reserved");
            Equal(40, paths.Distinct().Count());
        });
        Test("clip name: a cancelled or failed clip leaves nothing and frees the name", () =>
        {
            var first = ClipName.Reserve(folder, "CANCEL.MOV", "m00s01f000", "m00s02f000");
            Equal((0L, null), (new FileInfo(first.Path!).Length, first.Problem));
            first.Cancel();
            True(!File.Exists(first.Path), "file removed");
            Equal(first.Path, ClipName.Reserve(folder, "CANCEL.MOV", "m00s01f000", "m00s02f000").Path);
        });
        Test("clip name: illegal characters, odd and very long names", () =>
        {
            Equal("a_b_c_d_m1-m2.mp4", ClipName.FileName("a:b?c/d.mov", "m1", "m2", 1));
            Equal("my.holiday_m1-m2.mp4", ClipName.FileName("my.holiday.mov", "m1", "m2", 1));
            Equal("video_m1-m2.mp4", ClipName.FileName("", "m1", "m2", 1));
            Equal("çĞ 日本_m1-m2_7.mp4", ClipName.FileName("çĞ 日本.mov", "m1", "m2", 7));
            Equal(255, ClipName.FileName(new string('x', 250) + ".mov", "m00s10f100", "m00s12f030", 12).Length);
            True(File.Exists(ClipName.Reserve(folder, new string('x', 250) + ".mov", "m00s10f100", "m00s12f030").Path), "long name can be created");
        });
        Test("clip name: a folder that cannot be used gives a reason, no exception", () =>
        {
            string file = NewFile(NewFolder("clipfail"), "not a folder");
            foreach (string bad in new[] { file, "relative", "", @"Q:\nowhere<>\x" })
            {
                var r = ClipName.Reserve(bad, "A.MOV", "m1", "m2");
                Equal((null, SaveFailure.FolderUnreachable, true), (r.Path, r.Problem!.Failure, r.Problem.FolderIsTheCause), bad);
            }
        });
    }
}
