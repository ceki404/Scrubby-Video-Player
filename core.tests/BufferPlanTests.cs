using System.Runtime.CompilerServices;
using static FramePlayer.Core.BufferPlan;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

internal static class BufferPlanTests
{
    /// Runs itself when the test program starts, ahead of the tests Program.cs lists: Program.cs belonged to another
    /// builder on the night this was written. Its results are counted in the same TOTAL. To make it an ordinary
    /// test, delete this method and add BufferPlanTests.Run() to Program.cs.
#pragma warning disable CA2255 // "module initializers are for application code": this is one
    [ModuleInitializer]
    internal static void RunAtStart()
    {
        if (!Environment.GetCommandLineArgs().Contains("--png-levels")) Run();
    }
#pragma warning restore CA2255

    public static void Run()
    {
        Test("buffer: bytes per frame as the engine stores them", () =>
        {
            Equal(24_883_200L, BytesPerFrame(3840, 2160, true), "4K 10-bit");
            Equal(12_441_600L, BytesPerFrame(3840, 2160, false), "4K 8-bit");
            Equal(6_220_800L, BytesPerFrame(1920, 1080, true), "1080p 10-bit");
            Equal(3_110_400L, BytesPerFrame(1920, 1080, false), "1080p 8-bit");
            Equal(BytesPerFrame(1920, 1080, false), BytesPerFrame(1080, 1920, false), "portrait");
            Equal(BytesPerFrame(854, 480, false), BytesPerFrame(853, 479, false), "odd sizes are stored rounded up to even");
            Equal(99_532_800L, BytesPerFrame(7680, 4320, true), "8K 10-bit");
        });
        Test("buffer: 4 GB hold 172 frames of 4K and 1,380 of 1080p (the 0.9.0 measurement)", () =>
        {
            Equal(172, Frames(4 * Gb, 3840, 2160, true));
            Equal(172, Reference4K(4 * Gb).Frames);
            Equal(1380, Reference1080p(4 * Gb).Frames);
            True(Math.Abs(Reference4K(4 * Gb).Seconds - 172 / 60.0) < 1e-9, "2.87 s at 60 fps");
            True(Math.Abs(Reference1080p(4 * Gb).Seconds - 23) < 1e-9, "23 s at 60 fps");
            Equal(43, Frames(1 * Gb, 3840, 2160, true), "1 GB");
            Equal(258, Frames(6 * Gb, 3840, 2160, true), "6 GB");
        });
        Test("buffer: frames for a given video", () =>
        {
            var real = Holds(4 * Gb, 3840, 2160, true, 119.95, 2437);
            Equal(172, real.Frames);
            True(Math.Abs(real.Seconds - 1.434) < 0.001, "172 frames are 1.43 s at 119.95 fps");
            Equal(600, Frames(4 * Gb, 1920, 1080, false, 600), "never more than the video has");
            Equal(MinFrames, Frames(1 * Mb, 3840, 2160, true), "never fewer than the engine's minimum");
            Equal(MinFrames, Frames(0, 3840, 2160, true, 5), "a video shorter than the minimum");
            Equal(0.0, Holds(Gb, 1920, 1080, false, 0).Seconds, "a single picture has no rate");
        });
        Test("buffer: playback-only size", () =>
        {
            Equal(34, PlaybackFrames(119.95), "120 fps: 30 ahead + the one on screen + 3 behind");
            Equal(19, PlaybackFrames(60));
            Equal(MinFrames, PlaybackFrames(30));
            Equal(MinFrames, PlaybackFrames(0));
            Equal(64, PlaybackFrames(240));
            Equal(34 * 24_883_200L, PlaybackBytes(3840, 2160, true, 119.95), "0.8 GB instead of 4 for the real clip");
            True(PlaybackBytes(1920, 1080, false, 60) < 64 * Mb, "1080p60: under 64 MB");
        });

        // Dedicated GB -> default, safe limit, slider maximum, in GB.
        (int Card, double Default, double Safe, double Max)[] cards =
        [
            (2, 0.5, 0.5, 1.75), (4, 2, 2, 3.5), (6, 3, 4, 5.5), (8, 4, 5.75, 7.25),
            (10, 4, 7.5, 9), (12, 4, 9.25, 10.75), (16, 4, 13, 14.5), (24, 4, 20, 21.5),
        ];
        Test("buffer: default, safe limit and slider for cards of 2 to 24 GB", () =>
        {
            foreach (var (card, start, safe, max) in cards)
            {
                BufferLimits l = Limits(card * Gb, 16 * Gb);
                Equal((start, safe, max, 0.25, 0.25, false),
                    (InGb(l.Default), InGb(l.SafeLimit), InGb(l.Max), InGb(l.Min), InGb(l.Step), l.OnSharedMemory), $"{card} GB card:");
            }
        });
        Test("buffer: while a clip is saved it keeps 1.5 GB below the safe limit, but never less than the minimum", () =>
        {
            Equal((6.0, 0.5, 0.25), (InGb(WhileSavingClip(Limits(10 * Gb, 0))), InGb(WhileSavingClip(Limits(4 * Gb, 0))), InGb(WhileSavingClip(Limits(2 * Gb, 0)))));
        });
        Test("buffer: cards report a little less than their nominal memory", () =>
        {
            // What Windows shows for 4, 6, 8, 10, 12 and 24 GB cards, in MB.
            (long Mb, double Default, double Safe)[] reported = [(4018, 2, 2), (6009, 3, 3.75), (8031, 4, 5.5), (10053, 4, 7.25), (12050, 4, 9), (24142, 4, 19.75)];
            foreach (var (mb, start, safe) in reported)
            {
                BufferLimits l = Limits(mb * Mb, 16 * Gb);
                Equal((start, safe), (InGb(l.Default), InGb(l.SafeLimit)), $"{mb} MB card:");
            }
        });
        Test("buffer: a card's memory as printed on the box", () =>
        {
            Same([4.0, 6, 8, 10, 12, 24], new long[] { 4018, 6009, 8031, 10053, 12050, 24142 }.Select(mb => NominalGb(mb * Mb)));
            Same([0.1, 0.5, 1, 1.5, 2, 2.5, 0], new long[] { 128, 512, 1024, 1536, 2048, 2560, 0 }.Select(mb => NominalGb(mb * Mb)));
        });
        Test("buffer: every card size gives an ordered slider", () =>
        {
            for (long dedicated = 0; dedicated <= 48 * Gb; dedicated += 100 * Mb)
                foreach (long shared in new[] { 0, 1 * Gb, 2 * Gb, 4 * Gb, 8 * Gb, 16 * Gb, 64 * Gb })
                {
                    BufferLimits l = Limits(dedicated, shared);
                    string what = $"{dedicated / Mb} MB dedicated, {shared / Gb} GB shared: {l}";
                    True(l.Min == Step && l.Min <= l.Default && l.Default <= l.SafeLimit && l.SafeLimit <= l.Max, what);
                    True(l.Default <= DefaultBytes, what);
                    True(new[] { l.Min, l.Default, l.SafeLimit, l.Max }.All(b => b % Step == 0), "whole steps: " + what);
                    if (!l.OnSharedMemory) True(l.Max < dedicated && l.SafeLimit <= dedicated - Gb / 2, "inside the card: " + what);
                }
        });
        Test("buffer: the safe limit never shrinks when the card grows", () =>
        {
            long before = 0;
            for (long dedicated = SmallestRealCard; dedicated <= 48 * Gb; dedicated += 50 * Mb)
            {
                BufferLimits l = Limits(dedicated, 0);
                True(l.SafeLimit >= before, $"{dedicated / Mb} MB");
                before = l.SafeLimit;
            }
        });
        Test("buffer: integrated graphics use a cautious share of the PC's memory", () =>
        {
            // Shared GB (half the PC's memory) -> default, safe, max.
            (int Shared, double Default, double Safe, double Max)[] laptops = [(2, 0.25, 0.5, 1), (4, 0.5, 1, 2), (8, 1, 2, 4), (16, 2, 4, 8), (32, 4, 8, 16), (64, 4, 16, 32)];
            foreach (var (shared, start, safe, max) in laptops)
                foreach (long dedicated in new[] { 0, 128 * Mb, 512 * Mb })
                {
                    BufferLimits l = Limits(dedicated, shared * Gb);
                    Equal((start, safe, max, true), (InGb(l.Default), InGb(l.SafeLimit), InGb(l.Max), l.OnSharedMemory), $"{shared} GB shared, {dedicated / Mb} MB dedicated:");
                }
        });
        Test("buffer: nothing known about the card", () =>
        {
            BufferLimits l = Limits(0, 0);
            Equal((0.5, 0.5, 4.0, true), (InGb(l.Default), InGb(l.SafeLimit), InGb(l.Max), l.OnSharedMemory));
            Equal(l, Limits(-5, -5), "nonsense is treated as nothing");
        });

        Test("chart: about ten cards, smallest first, with what the default holds", () =>
        {
            var chart = Chart;
            Equal(11, chart.Count);
            Equal("GTX 1650", chart[0].Name);
            Equal("RTX 4090", chart[^1].Name);
            True(chart.Zip(chart.Skip(1), (a, b) => a.MemoryBytes <= b.MemoryBytes).All(ok => ok), "sorted by memory");
            True(chart.All(c => !c.IsUsersCard), "nobody's card is marked");
            foreach (CardEstimate c in chart)
            {
                BufferLimits l = Limits(c.MemoryBytes, 0);
                Equal((l.Default, l.SafeLimit), (c.SuggestedBytes, c.SafeLimitBytes), c.Name);
                Equal((Reference4K(l.Default), Reference1080p(l.Default)), (c.Holds4K, c.Holds1080p), c.Name);
            }
            Equal((2.0, 86, 690), (InGb(chart[0].SuggestedBytes), chart[0].Holds4K.Frames, chart[0].Holds1080p.Frames), "GTX 1650");
            Equal((4.0, 172, 1380), (InGb(chart[^1].SuggestedBytes), chart[^1].Holds4K.Frames, chart[^1].Holds1080p.Frames), "RTX 4090");
        });
        Test("chart: the user's card is found in the list", () =>
        {
            var chart = ChartWith("NVIDIA GeForce RTX 3080", 10053 * Mb, 16 * Gb);
            Equal(11, chart.Count);
            CardEstimate own = chart.Single(c => c.IsUsersCard);
            Equal(("RTX 3080", 10053 * Mb, 4 * Gb, 7 * Gb + Gb / 4), (own.Name, own.MemoryBytes, own.SuggestedBytes, own.SafeLimitBytes));
            Equal(6, chart.ToList().IndexOf(own), "in the listed card's place");
        });
        Test("chart: a card that is not listed gets its own bar, by memory", () =>
        {
            var ti = ChartWith("NVIDIA GeForce RTX 3080 Ti", 12 * Gb, 16 * Gb);
            Equal(12, ti.Count);
            Equal("NVIDIA GeForce RTX 3080 Ti", ti.Single(c => c.IsUsersCard).Name);
            Same(["RTX 3060", "RTX 4070", "NVIDIA GeForce RTX 3080 Ti", "RTX 4080"], ti.Skip(7).Take(4).Select(c => c.Name));

            var laptop = ChartWith("NVIDIA GeForce RTX 3080 Laptop GPU", 16 * Gb, 16 * Gb);
            Equal(12, laptop.Count); // "Laptop GPU" is not the desktop card
            var variant = ChartWith("NVIDIA GeForce RTX 3060", 8 * Gb, 16 * Gb);
            Equal(12, variant.Count); // the 8 GB RTX 3060 is not the listed 12 GB one
            Equal(6, variant.ToList().FindIndex(c => c.IsUsersCard), "after the other 8 GB cards");

            var big = ChartWith("NVIDIA GeForce RTX 5090", 32 * Gb, 32 * Gb);
            True(big[^1].IsUsersCard, "largest card comes last");
        });
        Test("chart: integrated graphics and nameless cards", () =>
        {
            var intel = ChartWith("Intel(R) UHD Graphics 630", 128 * Mb, 8 * Gb);
            True(intel[0].IsUsersCard, "no memory of its own: first bar");
            Equal((1.0, 2.0), (InGb(intel[0].SuggestedBytes), InGb(intel[0].SafeLimitBytes)), "from the shared memory");
            Equal("This PC's graphics", ChartWith(null, 0, 0)[0].Name);
            Equal("This PC's graphics", ChartWith("  ", 0, 0)[0].Name);
            Equal(1, ChartWith("x", -1, -1).Count(c => c.IsUsersCard));
        });

        long frame4K = BytesPerFrame(3840, 2160, true), frame1080 = BytesPerFrame(1920, 1080, false);
        Test("test sizes: a ladder up to the safe limit", () =>
        {
            Same([0.5, 1, 2, 3, 4, 6, 7.5], TestSizes(Limits(10 * Gb, 0), frame4K, 2437).Select(InGb)); // 0.25 GB of 4K is the minimum anyway
            Same([0.25, 0.5, 1, 2, 3, 4, 6, 7.5], TestSizes(Limits(10 * Gb, 0), frame1080, 100000).Select(InGb));
            Same([0.5, 1, 2], TestSizes(Limits(4 * Gb, 0), frame4K, 2437).Select(InGb));
            Same([0.5], TestSizes(Limits(2 * Gb, 0), frame4K, 2437).Select(InGb));
            Same([0.25, 0.5], TestSizes(Limits(2 * Gb, 0), frame1080, 100000).Select(InGb));
        });
        Test("test sizes: nothing beyond the size that holds the whole video", () =>
        {
            Same([0.25, 0.5, 1, 2], TestSizes(Limits(10 * Gb, 0), frame1080, 600).Select(InGb)); // 600 frames are 1.74 GB
            Same([0.5], TestSizes(Limits(10 * Gb, 0), frame4K, 20).Select(InGb));
        });
        Test("test sizes: a video too big for the card still gets one size", () =>
            Same([0.5], TestSizes(Limits(2 * Gb, 0), BytesPerFrame(7680, 4320, true), 1000).Select(InGb)));

        Test("suggestion: smallest clean size plus the margin", () =>
        {
            var s = Suggest([(Gb / 2, 31), (1 * Gb, 12), (2 * Gb, 3), (3 * Gb, 0), (4 * Gb, 0)], 7 * Gb + Gb / 2);
            Equal(new BufferSuggestion(4 * Gb + Gb / 2, 3 * Gb, false, false), s);
            Equal(Gb / 2, Suggest([(Gb / 4, 0), (Gb / 2, 0)], 8 * Gb).Bytes, "0.25 GB clean: 0.375 rounded up to the step");
        });
        Test("suggestion: a clean size below a late one does not count", () =>
            Equal(new BufferSuggestion(6 * Gb, 4 * Gb, false, false), Suggest([(1 * Gb, 0), (2 * Gb, 4), (4 * Gb, 0), (6 * Gb, 0)], 8 * Gb)));
        Test("suggestion: capped by memory", () =>
        {
            Equal(new BufferSuggestion(2 * Gb, 2 * Gb, false, true), Suggest([(1 * Gb, 5), (2 * Gb, 0)], 2 * Gb), "no room for the margin");
            Equal(new BufferSuggestion(2 * Gb + Gb / 2, 2 * Gb, false, true), Suggest([(1 * Gb, 5), (2 * Gb, 0)], 2 * Gb + Gb / 2));
        });
        Test("suggestion: late even at the largest size is said honestly", () =>
        {
            Equal(new BufferSuggestion(2 * Gb, 0, true, true), Suggest([(Gb / 2, 40), (1 * Gb, 22), (2 * Gb, 7)], 2 * Gb));
            Equal(new BufferSuggestion(0, 0, false, false), Suggest([], 2 * Gb), "nothing tested, nothing suggested");
        });
        Test("suggestion: never more than the whole video needs", () =>
        {
            long whole = 600 * frame1080; // 1.74 GB
            Equal(new BufferSuggestion(7 * Gb / 4, 2 * Gb, false, false), Suggest([(1 * Gb, 2), (2 * Gb, 0)], 8 * Gb, whole));
            Equal(3 * Gb / 4, Suggest([(Gb / 2, 0), (1 * Gb, 0)], 8 * Gb, whole).Bytes, "a small clean size keeps its margin");
            Equal(Step, Suggest([(Gb / 4, 0)], 8 * Gb, 20 * frame1080).Bytes, "a tiny video: one step");
        });
    }

    static double InGb(long bytes) => (double)bytes / Gb;
}
