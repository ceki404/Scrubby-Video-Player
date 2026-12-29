using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using FramePlayer.Core;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// How late a step key arrives in the real window, whatever else the window is doing.
sealed partial class AppTest
{
    static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;

    sealed record Delays(string Name, double[] Handled, double[] Drawn, double[] Probe, int Keys, int Misses);

    void Latency()
    {
        Opened();
        WaitForCache();
        Expect(Until(() => window.MemoryTidied != null, 5), $"after opening, with no step key down, .NET's memory was cleaned up ({window.MemoryTidied?.TotalMilliseconds:F1} ms)");
        GoTo(player.FrameCount / 2);
        Measure("warm-up", 3, null);

        var all = new List<Delays> { Measure("nothing else going on", 10, null) };
        all.Add(Measure("(a) read-out and timeline moving 120 times/s", 15, UpdateBar));
        all.Add(Measure("(a) held key, 30 frames/s, other key taps", 5, null, held: true));
        all.Add(Measure("(c) a save and its notices every 0.8 s", 15, stop =>
        {
            while (!stop.WaitOne(800)) Ui(() => window.Run(PlayerAction.SaveFrame));
        }));
        Expect(Until(() => Directory.GetFiles(SaveFolder).All(IsWholePng), 20) && Directory.GetFiles(SaveFolder).Length > 10, $"{Directory.GetFiles(SaveFolder).Length} frames saved meanwhile");

        string[] folders = [BigFolder("2000 a"), BigFolder("2000 b")];
        var opening = new List<Delays>();
        for (int i = 0; i < 6; i++)
        {
            string clip = Path.Combine(folders[i % 2], "IMG_1000.mp4");
            Ui(() => window.Open(clip));
            FirstPicture(clip);
            opening.Add(Measure($"(b) opening {i + 1}", 5, null));
        }
        Expect(Until(() => window.Side.FolderRows.Count == 2000 && window.Side.FolderRows.All(r => r.Duration != ""), 60), "2,000 rows, all with their durations");
        all.Add(new Delays("(b) 2,000-file folder filling after opening, 6 times", [.. opening.SelectMany(d => d.Handled)], [.. opening.SelectMany(d => d.Drawn)],
            [.. opening.SelectMany(d => d.Probe)], opening.Sum(d => d.Keys), opening.Sum(d => d.Misses)));

        Table(all);
    }

    void Table(List<Delays> all)
    {
        Line("  milliseconds                                            | key message -> HoldStep     | key message -> draw call    | wait of a real key press");
        Line("  while                                              keys |   avg    p95    p99    max |   avg    p95    p99    max |   avg    p95    p99    max | misses");
        foreach (Delays d in all) Line($"  {d.Name,-52} {d.Keys,4} | {Row(d.Handled)} | {Row(d.Drawn)} | {Row(d.Probe)} | {d.Misses}");
        foreach (Delays d in all)
        {
            Expect(d.Handled.Length == d.Keys && Percentile(d.Handled, 0.99) < 2 && d.Handled.DefaultIfEmpty(99).Max() < 5, $"{d.Name}: key to HoldStep p99 {Percentile(d.Handled, 0.99):F2} < 2 ms, max {d.Handled.DefaultIfEmpty(99).Max():F2} < 5 ms");
            // Presses that came before the next frame was decoded, right after opening, wait for the decoder instead.
            if (d.Misses > 0) Line($"  {d.Name}: {d.Misses} presses came before their frame was decoded; key to draw p99 {Percentile(d.Drawn, 0.99):F2} ms, max {d.Drawn.DefaultIfEmpty(99).Max():F2} ms");
            else Expect(Percentile(d.Drawn, 0.99) < 2 && d.Drawn.DefaultIfEmpty(99).Max() < 5, $"{d.Name}: key to draw p99 {Percentile(d.Drawn, 0.99):F2} < 2 ms, max {d.Drawn.DefaultIfEmpty(99).Max():F2} < 5 ms");
        }
    }

    /// The first picture is enough: keys come while everything else is still being set up.
    void FirstPicture(string path)
    {
        while (!Ui(() => window.OpenPath == path && player.ShownFrame >= 0)) Thread.Sleep(1);
    }

    void UpdateBar(ManualResetEvent stop)
    {
        var clock = Stopwatch.StartNew();
        int count = player.FrameCount;
        for (long n = 0; !stop.WaitOne(0); n++)
        {
            while (clock.Elapsed.TotalSeconds < n / 120.0) Thread.Sleep(1);
            window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Bar.SetFrame((int)(n * 7 % count)));
        }
    }

    Delays Measure(string name, double seconds, Action<ManualResetEvent>? also, bool held = false, Action? beforeKey = null)
    {
        var posted = new ConcurrentQueue<long>();
        var sent = new List<long>();
        var handled = new List<double>();
        var drawnAt = new List<long>();
        var probe = new ConcurrentBag<double>();
        int misses = player.Misses;
        using var stop = new ManualResetEvent(false);

        var hooks = window.Dispatcher.Hooks;
        long started = 0;
        int left = 0;
        void LostFront(object? s, EventArgs e) => left++;
        Ui(() => { if (!window.IsActive) left++; window.Deactivated += LostFront; });
        void Started(object? s, DispatcherHookEventArgs e) => started = Stopwatch.GetTimestamp();
        void Completed(object? s, DispatcherHookEventArgs e)
        {
            if (started != 0 && Ms(started, Stopwatch.GetTimestamp()) is > 4 and var ms) Line($"    (one piece of work took {ms:F1} ms: {e.Operation.Priority}, {WorkName(e.Operation)})");
            started = 0;
        }
        Ui(() => { hooks.OperationStarted += Started; hooks.OperationCompleted += Completed; });
        var clock = Stopwatch.StartNew();
        TimeSpan pauses = GC.GetTotalPauseDuration();
        int[] collections = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
        window.StepHandedOver = () =>
        {
            if (!posted.TryDequeue(out long at)) return;
            handled.Add(Ms(at, Stopwatch.GetTimestamp()));
            if (handled[^1] > 2) Line($"    (key {handled.Count} waited {handled[^1]:F1} ms, {clock.ElapsedMilliseconds} ms in; memory clean-up pauses so far {(GC.GetTotalPauseDuration() - pauses).TotalMilliseconds:F1} ms, clean-ups {GC.CollectionCount(0) - collections[0]}/{GC.CollectionCount(1) - collections[1]}/{GC.CollectionCount(2) - collections[2]})");
        };
        player.StepDrawn = d => { lock (drawnAt) drawnAt.Add(d.Time); };

        Thread? other = also == null ? null : new Thread(() => also(stop)) { IsBackground = true };
        other?.Start();
        // Windows hands out real key presses only when no other message waits, and WPF keeps one waiting as long as it
        // has work above input priority. Work just above that priority waits equally long.
        var prober = new Thread(() =>
        {
            var random = new Random(2);
            while (!stop.WaitOne(random.Next(8, 25)))
            {
                long at = Stopwatch.GetTimestamp();
                window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => probe.Add(Ms(at, Stopwatch.GetTimestamp())));
            }
        }) { IsBackground = true };
        prober.Start();

        var dice = new Random(1);
        for (int i = 0; clock.Elapsed.TotalSeconds < seconds; i++)
        {
            int key = (i / 20) % 2 == 0 ? NextKey : PreviousKey;
            beforeKey?.Invoke();
            long at = Stopwatch.GetTimestamp();
            posted.Enqueue(at);
            sent.Add(at);
            KeyDown(key);
            Thread.Sleep(held ? 700 : dice.Next(8, 25)); // held: the engine's clock repeats, 30 a second
            KeyUp(key);
            Thread.Sleep(dice.Next(15, 40));
        }
        stop.Set();
        other?.Join();
        prober.Join();
        Settle();
        Thread.Sleep(50);
        window.StepHandedOver = null;
        player.StepDrawn = null;
        Ui(() => { hooks.OperationStarted -= Started; hooks.OperationCompleted -= Completed; window.Deactivated -= LostFront; });
        if (left > 0) Expect(false, $"{name}: another window was in front, so these numbers do not count");

        if (GC.CollectionCount(0) > collections[0]) Line($"    ({name}: {GC.CollectionCount(0) - collections[0]} memory clean-ups, {(GC.GetTotalPauseDuration() - pauses).TotalMilliseconds:F1} ms of pauses in all)");

        // The first draw after each press belongs to it; at an end of the video there is none.
        var drawn = new List<double>();
        for (int i = 0; i < sent.Count; i++)
        {
            long until = i + 1 < sent.Count ? sent[i + 1] : long.MaxValue, first = drawnAt.FirstOrDefault(t => t >= sent[i] && t < until);
            if (first != 0) drawn.Add(Ms(sent[i], first));
        }
        return new Delays(name, [.. handled], [.. drawn], [.. probe], sent.Count, player.Misses - misses);
    }

    static string WorkName(DispatcherOperation operation) =>
        (typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(operation) as Delegate)?.Method is { } method
            ? $"{method.DeclaringType?.Name}.{method.Name}" : "?";

    static double Percentile(double[] values, double share)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? double.NaN : sorted[(int)Math.Min(share * sorted.Length, sorted.Length - 1)];
    }

    static string Row(double[] v) => v.Length == 0 ? "    -      -      -      -" : $"{v.Average(),5:F2} {Percentile(v, 0.95),6:F2} {Percentile(v, 0.99),6:F2} {v.Max(),6:F2}";

    /// A folder with 2,000 names of one small video.
    static string BigFolder(string name)
    {
        string folder = Path.Combine(Work, name), original = Path.Combine(Work, name + " original.mp4");
        if (Directory.Exists(folder) && Directory.GetFiles(folder).Length == 2000) return folder;
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(AppTestRunner.Root, "testclips", "av", "av_720p30_noaudio.mp4"), original, true);
        for (int i = 0; i < 2000; i++)
        {
            string file = Path.Combine(folder, $"IMG_{i}.mp4");
            if (!File.Exists(file) && !Input.CreateHardLinkW(file, original, 0)) File.Copy(original, file);
        }
        return folder;
    }

    /// The same, with everything that came with 1.0.0 attached and busy, one thing after the other. Each time first
    /// the held keys of "steps", then the delays of "latency".
    void LatencyWired()
    {
        Opened();
        WaitForCache();
        string real = player.Index!.Path;
        int middle = player.FrameCount / 2, last = player.FrameCount - 1;
        GoTo(middle);
        Measure("warm-up", 3, null);
        var all = new List<Delays>();
        Action? before = null;
        void Scene(string name, double seconds = 10)
        {
            WaitForCache();
            GC.Collect(); // what the check itself left behind while setting the scene up is not the user's: cleaned up before the keys are timed
            HoldCheck($"{name}: hold D", NextKey, false, 28, 33, 1, middle, before);
            HoldCheck($"{name}: hold A", PreviousKey, false, 28, 33, -1, middle, before);
            HoldCheck($"{name}: hold Ctrl+D", NextKey, true, 80, 100, 1, middle, before);
            GoTo(middle);
            all.Add(Measure(name, seconds, null, beforeKey: before));
        }

        // (a) The side menu on Playlists, the open video played from a playlist, flags on the rows.
        string folder = FreshFolder("wired");
        SideMenu side = window.Side;
        string id = Ui(() => window.Playlists.CreateAndAdd("Review", real)!.Id);
        for (int i = 0; i < 12; i++)
        {
            string video = Path.Combine(folder, $"take {i + 1}.mp4");
            File.Copy(TestClips("av", "av_720p30_noaudio.mp4"), video);
            Ui(() => { window.Playlists.Add(id, video); window.Tags.Set(video, i % 3, true); if (i % 4 == 0) window.Tags.Set(video, 2, true); });
        }
        Ui(() => { window.Playlists.CreateAndAdd("Second list", real); window.Tags.Set(real, 0, true); window.Tags.Set(real, 1, true); });
        Click(Ui(() => side.TabStrip.TabButtons[1]));
        Until(() => side.TreeRows.Count == 2);
        ClickRow(() => side.PlaylistsList.RowOf(side.TreeRows.First(r => r.Kind == RowKind.Playlist && r.Name == "Review")));
        Until(() => side.TreeRows.Count == 15);
        ClickRow(() => side.PlaylistsList.RowOf(side.TreeRows.First(r => r.Kind == RowKind.Video && r.Path == real)));
        Opened(real);
        Expect(Until(() => side.Tab == SideMenuTab.Playlists && side.Playing == PlaySource.Playlist(id) && side.TreeRows.Count == 15 && side.TreeRows.Count(r => r.Tags.Count > 0) == 13 && Bar.CanGoNext),
            $"(a) the Playlists tab with an open playlist of 13 videos, each with its flags; the open video is played from it ({Ui(() => side.TreeRows.Count)} rows)");
        Scene("(a) side menu on Playlists, with tags");

        // (b) Subtitles on, with a new line every tenth of a second.
        string srt = Path.Combine(folder, "busy.srt");
        static string Stamp(int tenths) => $"00:00:{tenths / 10:00},{tenths % 10}00";
        File.WriteAllLines(srt, Enumerable.Range(0, 300).SelectMany(i => new[] { $"{i + 1}", $"{Stamp(i)} --> {Stamp(i + 1)}", $"Line {i} of the subtitles", "" }));
        SubtitleTrack? track = Ui(() => player.AddSubtitleFile(srt));
        Ui(() => { player.SelectSubtitles(track); player.SubtitlesOn = true; });
        Expect(track != null && Until(() => window.MoreMenu.Subtitles!.IsOn && player.SubtitleState == SubtitleLoadState.Ready, 10) && player.SelectedSubtitles == track, $"(b) subtitles shown, a new line every 0.1 s ({player.SubtitleState})");
        Scene("(b) subtitles on");

        // (c) A loop range around the frames stepped through.
        GoTo(middle - 300); Tap(LeftBracket);
        GoTo(middle + 300); Tap(RightBracket);
        Expect(player.LoopRange == (middle - 300, middle + 300) && Ui(() => Bar.Timeline.Loop is { IsOn: true }), $"(c) a loop range set ({player.LoopRange})");
        Scene("(c) a loop range set");

        // (d) The … menu open whenever a step key goes down. The key closes it, so it is opened again before every key.
        int closed = 0;
        before = () =>
        {
            Ui(() => { if (!window.More.IsOpen) Bar.MoreButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); });
            Settle();
            if (!Ui(() => window.More.IsOpen)) closed++;
        };
        Scene("(d) the … menu open when the key goes down", 15);
        Expect(closed == 0 && !Ui(() => window.More.IsOpen) && all[^1].Keys > 20, $"(d) the menu was open at every one of the {all[^1].Keys} presses, and each press closed it ({closed} times it was not open)");
        before = null;

        // (e) A clip being saved the whole time: when one is finished the next one starts.
        Expect(Until(() => Bar.CanSaveClips, 10), "this PC has a video encoder for clips");
        GoTo(0); Tap(LeftBracket);
        GoTo(last); Tap(RightBracket);
        int clips = 0, idle = 0;
        using (var stop = new ManualResetEvent(false))
        {
            var saver = new Thread(() =>
            {
                while (!stop.WaitOne(50))
                    if (!Ui(() => window.IsSavingClip)) { Ui(() => window.Run(PlayerAction.SaveClip)); clips++; }
            }) { IsBackground = true };
            saver.Start();
            Expect(Until(() => window.IsSavingClip && Bar.ClipProgress > 0, 30), "(e) a clip of the whole video is being saved");
            // (Asked without the interface thread: a question to it would wait until it is free, and the key after it would never meet it busy.)
            before = () => { if (!window.IsSavingClip) idle++; };
            Scene("(e) a clip being saved");
            // In fullscreen the progress is a small window of its own. A step key closes it, and it stays away while the stepping goes on.
            Tap(FullscreenKey);
            bool progress = Until(() => window.IsFullscreen && window.FullscreenNotice is { IsVisible: true, View.Current.Text: "Saving clip" }, 8);
            Scene("(e) a clip being saved, in fullscreen");
            bool away = Ui(() => window.FullscreenNotice is not { IsVisible: true });
            Expect(progress && away && Until(() => window.FullscreenNotice is { IsVisible: true, View.Current.Text: "Saving clip" }, 8),
                $"(e) in fullscreen the progress notice shows ({progress}), is away while keys are stepping ({away}) and comes back when they have stopped");
            Tap(Esc);
            Until(() => !window.IsFullscreen);
            before = null;
            stop.Set();
            saver.Join();
        }
        if (Ui(() => window.IsSavingClip)) Click(Bar.SaveClipButton);
        Expect(Until(() => !window.IsSavingClip, 30) && idle <= clips, $"(e) clips started one after the other: {clips}; at {idle} of the presses the next one was just about to start");
        NoNotice();

        // (f) The settings window open, on Performance; the main window in front again.
        Tap(Comma, ctrl: true);
        SettingsWindow settings = Ui(() => window.OpenSettingsWindow!);
        Ui(() => settings.Open(SettingsSection.Performance));
        Settle();
        Expect(ToFront() && Ui(() => settings.IsVisible), "(f) the settings window is open and the main window is in front again, the keyboard on the video");
        Scene("(f) the settings window open");
        Ui(settings.Close);

        Table(all);
    }
}
