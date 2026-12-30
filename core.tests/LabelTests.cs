using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

internal static class LabelTests
{
    public static void Run()
    {
        var sixty = FrameTimeline.ConstantRate(60 * 3600 + 60 * 134 + 12, 60, 1); // 1 h 2 m 14 s and 12 frames
        var clip = FrameTimeline.ConstantRate(291 * 60 + 12, 60, 1);              // last frame m04s51f011
        var fast = FrameTimeline.ConstantRate(1200, 2399, 20);                    // 119.95 fps
        // Milliseconds, not starting at 0: seconds 0 (3 frames), 1 (1 frame), 2 (none), 3 (2 frames).
        var variable = new FrameTimeline([5000, 5033, 5999, 6000, 8000, 8500], 1, 1000);

        Test("label: first frame", () => Equal("m00s00f000", PositionLabel.Format(sixty, 0)));
        Test("label: second rollover", () =>
        {
            Equal("m00s00f059", PositionLabel.Format(sixty, 59));
            Equal("m00s01f000", PositionLabel.Format(sixty, 60));
        });
        Test("label: 59 to 60 seconds", () =>
        {
            Equal("m00s59f059", PositionLabel.Format(sixty, 3599));
            Equal("m01s00f000", PositionLabel.Format(sixty, 3600));
            Equal("m02s14f037", PositionLabel.Format(sixty, 134 * 60 + 37));
        });
        Test("label: one hour", () =>
        {
            Equal("m59s59f059", PositionLabel.Format(sixty, 215999));
            Equal("h01m00s00f000", PositionLabel.Format(sixty, 216000));
            Equal("h01m02s13f037", PositionLabel.Format(sixty, 216000 + 133 * 60 + 37));
        });
        Test("label: 119.95 fps, ordinals to 119, exact second borders", () =>
        {
            Equal("m00s00f119", PositionLabel.Format(fast, 119));
            Equal("m00s01f000", PositionLabel.Format(fast, 120)); // 120 / 119.95 = 1.0004 s
            Equal("m00s09f119", PositionLabel.Format(fast, 1199)); // 1080 is the first frame of second 9
        });
        Test("label: variable frame rate, counted from the first timestamp", () =>
            Same(["m00s00f000", "m00s00f001", "m00s00f002", "m00s01f000", "m00s03f000", "m00s03f001"],
                Enumerable.Range(0, 6).Select(i => PositionLabel.Format(variable, i))));
        Test("label: total is the last frame", () =>
        {
            Equal("m04s51f011", PositionLabel.Total(clip));
            Equal("m––s––f–––", PositionLabel.Total(new FrameTimeline([], 1, 60)));
        });
        Test("time: m:ss.mmm, rounded down, always in the second of the label", () =>
        {
            Equal("0:00.000", PositionLabel.Time(clip, 0));
            Equal("0:00.016", PositionLabel.Time(clip, 1));
            Equal("4:51.183", PositionLabel.Time(clip, clip.FrameCount - 1));
            Equal("0:00.992", PositionLabel.Time(fast, 119)); // 119 / 119.95 s
            Same(["0:00.000", "0:00.033", "0:00.999", "0:01.000", "0:03.000", "0:03.500"], Enumerable.Range(0, 6).Select(i => PositionLabel.Time(variable, i)));
            foreach (var t in new IFrameTimeline[] { clip, fast, variable })
                for (int i = 0; i < t.FrameCount; i++) Equal((long)t.Locate(i).Second, t.MillisecondsAt(i) / 1000);
        });
        Test("time: hours only when the video is an hour or longer", () =>
        {
            Equal("0:00:00.000", PositionLabel.Time(sixty, 0));
            Equal("0:02:14.616", PositionLabel.Time(sixty, 134 * 60 + 37));
            Equal("1:02:14.183", PositionLabel.Time(sixty, sixty.FrameCount - 1));
            Equal("59:59.000", PositionLabel.Time(FrameTimeline.ConstantRate(3600, 1, 1), 3599));
            Equal("0:59:59.000", PositionLabel.Time(FrameTimeline.ConstantRate(3601, 1, 1), 3599));
        });
        Test("timeline label: stamp, time or both; only the time while the stamp is switched off", () =>
        {
            string Shown(TimelineLabel choice, bool stamp) => PositionLabel.ForTimeline(clip, 61, choice, stamp);
            Same(["m00s01f001", "0:01.016", "m00s01f001 · 0:01.016"], Enum.GetValues<TimelineLabel>().Select(c => Shown(c, true)));
            Same(["0:01.016", "0:01.016", "0:01.016"], Enum.GetValues<TimelineLabel>().Select(c => Shown(c, false)));
        });
        Test("label: every frame's label parses back to the same frame", () =>
        {
            foreach (var t in new IFrameTimeline[] { clip, fast, variable })
                for (int i = 0; i < t.FrameCount; i++)
                    Equal(i, PositionLabel.Parse(PositionLabel.Format(t, i), t).Frame ?? -1);
        });

        void Goes(string text, int frame) => Test($"jump: '{text}'", () =>
        {
            var r = PositionLabel.Parse(text, sixty);
            Equal(null, r.Error);
            Equal(frame, r.Frame ?? -1);
        });
        Goes("m02s14f037", 134 * 60 + 37);
        Goes("m2s14f37", 134 * 60 + 37);
        Goes("s14", 14 * 60);
        Goes("f7", 7);
        Goes("m2", 7200);
        Goes("h1", 216000);
        Goes("h1m2s13f37", 216000 + 133 * 60 + 37);
        Goes("H01M02S13F037", 216000 + 133 * 60 + 37);
        Goes("  m 02 s14  f0 37 ", 134 * 60 + 37);
        Goes("m2f5", 7205);
        Goes("m0062", 62 * 3600);
        Goes("m62s13", 216000 + 133 * 60);

        void Refuses(string text, string message, IFrameTimeline timeline) => Test($"jump: '{text}' -> {message}", () =>
        {
            var r = PositionLabel.Parse(text, timeline);
            Equal(message, r.Error);
            Equal(null, r.Frame);
        });
        foreach (string bad in new[] { "", "  ", "abc", "14", "m", "m2s", "s14m2", "m2m3", "2m14s", "m-2", "m2.5", "m2s14f037x", "ſ14", "m٣" })
            Refuses(bad, "Type a position like m02s14f037", clip);
        Refuses("s60", "Seconds go from 00 to 59", clip);
        Refuses("m1s75", "Seconds go from 00 to 59", clip);
        Refuses("s99999999999999999999", "Seconds go from 00 to 59", clip);
        Refuses("h0m60", "Minutes go from 00 to 59", clip);
        Refuses("h1m75", "Minutes go from 00 to 59", sixty);
        Refuses("m2s14f060", "Second 14 has frames 000 to 059", clip);
        Refuses("s14f99999999999999999999", "Second 14 has frames 000 to 059", clip);
        Refuses("s0f120", "Second 0 has frames 000 to 119", fast);
        Refuses("m4s51f12", "Second 51 has frames 000 to 011", clip);
        Refuses("s1f1", "Second 1 has frames 000 to 000", variable);
        Refuses("s2", "Second 2 has no frames", variable);
        Refuses("m4s52", "The video ends at m04s51f011", clip);
        Refuses("m75", "The video ends at m04s51f011", clip);
        Refuses("h2", "The video ends at h01m02s14f011", sixty);
        Refuses("h99999999999999999999", "The video ends at m04s51f011", clip);
    }
}
