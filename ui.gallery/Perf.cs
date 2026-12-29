using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>What 120 frame updates per second cost the interface thread, and how late a key press is handled meanwhile.</summary>
internal static class Perf
{
    public sealed record Result(string Name, double[] UpdateMs, double[] BlockMs, double[] KeyMs, int KeysAtHandler, int Layouts, int Updates, int Renders);

    /// <summary>
    /// Things that happen once and may hold the interface thread: what the longest unbroken piece of work was, in ms.
    /// Filled by Run, in its window with the bar, a drop-down and 2,000 rows in the side menu.
    /// </summary>
    public static List<(string Name, double Ms)> OneOffs { get; } = [];

    public static async Task<List<Result>> Run(string folder, int seconds, Action<Result>? done)
    {
        Motion.Override = null;
        string videos = Dummy.FreshFolder(folder, "2000");
        for (int i = 0; i < 2000; i++) Dummy.Make(videos, $"IMG_{i}.MOV");
        using var durations = new DurationQueue((p, _) => Dummy.DurationOf(p));
        using var list = new FolderVideoList(durations);
        using var shelf = new LikedShelf(Path.Combine(folder, "data"));
        for (int i = 0; i < 20; i++) shelf.Like(Path.Combine(videos, $"IMG_{i}.MOV"));

        // The playlists tree at its fullest: 50 playlists of 40 videos, all open, and tags on every third video.
        string lists = Dummy.FreshFolder(folder, "lists");
        using var playlists = new PlaylistStore(lists);
        using var tags = new TagStore(lists);
        var ids = new List<string>();
        for (int p = 0; p < 50; p++)
        {
            ids.Add(playlists.Create($"Playlist {p + 1}")!.Id);
            for (int v = 0; v < 40; v++) playlists.Add(ids[p], Path.Combine(videos, $"IMG_{p * 40 + v}.MOV"));
        }
        for (int i = 0; i < 2000; i += 3) tags.Set(Path.Combine(videos, $"IMG_{i}.MOV"), i % 4, true);

        var side = new SideMenu { Tab = SideMenuTab.Playlists };
        side.Attach(list, durations, shelf, playlists, tags);
        side.OpenPlaylists = ids;
        var bar = Shots.Bar(b => { b.IsPlaying = true; b.Parts = new BarParts(true, true, true, true); b.Loop = LoopRange.None(Dummy.Video.FrameCount).SetStart(3600).SetEnd(8100); }); // with the stamp and a loop range
        var pane = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(side, Dock.Left);
        pane.Children.Add(side);
        pane.Children.Add(bar);
        var drop = Pages.Formats();
        pane.Children.Add(new Block { Rows = { drop, new Row { Title = "Hardware decoding", Trailing = new Switch { IsOn = true } } }, Width = 440, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24) });
        var window = Drive.Host(pane, 1280, 800);
        // On the screen, so that WPF really draws every update.
        (window.Left, window.Top) = (0, 0);
        window.Activate();
        await Task.Delay(1000);

        var results = new List<Result>();
        async Task Measure(string name, Action? also)
        {
            var result = await Measure1(name, window, bar, seconds, also);
            results.Add(result);
            Print(result);
            done?.Invoke(result);
        }
        await Measure("warm-up (not counted)", null);
        results.Clear();
        await Measure("nothing else going on", null);
        await Measure("while 2,000 files and durations load", () => list.SetOpenVideo(Path.Combine(videos, "IMG_1000.MOV")));
        bool loaded = await Drive.Until(() => side.FolderRows.Count == 2000 && side.FolderRows.All(r => r.Duration != ""), 20000);
        Console.WriteLine($"  list complete with all durations: {loaded}; rows realised: {Drive.Find<VideoRow>(side.FolderList).Count()}");
        string again = Dummy.FreshFolder(folder, "2000 more");
        for (int i = 0; i < 2000; i++) Dummy.Make(again, $"IMG_{i}.MOV");
        await Measure("while another 2,000 files load", () => list.SetOpenVideo(Path.Combine(again, "IMG_1000.MOV")));
        await Measure("while the list is scrolled", () => { });

        OneOffs.Clear();
        async Task Once(string name, Action act)
        {
            OneOffs.Add((name, await LongestBlock(act)));
            Console.WriteLine($"  {name}: the interface thread was busy for at most {OneOffs[^1].Ms:0.0} ms in one go");
        }
        var menu = Pages.ExampleMenu();
        menu.PlacementTarget = drop;
        await Once("drop-down list opens, first time", () => drop.IsOpen = true); // with building its popup window
        await Once("drop-down list closes", () => drop.IsOpen = false);
        await Once("drop-down list opens again", () => drop.IsOpen = true);
        drop.IsOpen = false;
        await Once("menu opens", () => menu.IsOpen = true);
        await Once("menu closes", () => menu.IsOpen = false);
        await Once("theme: dark to light", () => Theme.Apply(ThemeKind.Light));
        await Once("accent: another one", () => Theme.Apply(ThemeKind.Light, "sky"));
        await Once("theme: light to dark", () => Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent));
        var scroller = Drive.Find<ThinScrollViewer>(window).First();
        await Once("list scrolled by a page", () => scroller.ScrollToVerticalOffset(scroller.VerticalOffset + scroller.ViewportHeight));
        await Once("list scrolled to its end", scroller.ScrollToEnd);
        var tree = side.PlaylistsList;
        await Once("playlists tree: a playlist closes", () => tree.Activate(side.TreeRows[0]));
        await Once("playlists tree: a playlist opens", () => tree.Activate(side.TreeRows[0]));
        await Once("playlists tree: a video is added", () => playlists.Add(ids[20], Path.Combine(again, "IMG_5.MOV")));
        await Once("playlists tree: a video gets a tag", () => tags.Set(Path.Combine(videos, "IMG_1.MOV"), 2, true));
        await Once("playlists tree: scrolled by a page", () => Drive.Find<ThinScrollViewer>(tree).First().ScrollToVerticalOffset(3000));
        side.Detach();
        window.Close();
        return results;
    }

    private static async Task<Result> Measure1(string name, Window window, ControlsBar bar, int seconds, Action? also)
    {
        var updates = new List<double>();
        var blocks = new List<double>();
        var keys = new List<double>();
        var posted = new ConcurrentQueue<long>();
        int layouts = 0, atHandler = 0, renders = 0;
        bool scrolling = name.Contains("scrolled");

        // Everything the interface thread does runs as a dispatcher operation: this times each one.
        long started = 0;
        var hooks = Dispatcher.CurrentDispatcher.Hooks;
        void Started(object? s, DispatcherHookEventArgs e) => started = Stopwatch.GetTimestamp();
        void Completed(object? s, DispatcherHookEventArgs e)
        {
            if (started == 0) return; // began before the measurement
            double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            blocks.Add(ms);
            if (ms > 4) Console.WriteLine($"    (long: {ms:0.0} ms at priority {e.Operation.Priority}, {updates.Count / 120.0:0.0} s in)");
        }
        void LayoutUpdated(object? s, EventArgs e) => layouts++;
        void Rendering(object? s, EventArgs e) => renders++;
        nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
        {
            if (message == Drive.WmKeyDown && posted.TryDequeue(out long at)) keys.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
            return 0;
        }
        void Handler(object s, System.Windows.Input.KeyEventArgs e) => atHandler++;

        var source = HwndSource.FromHwnd(Drive.Handle(window))!;
        nint handle = source.Handle;
        source.AddHook(Hook);
        window.PreviewKeyDown += Handler;
        bar.LayoutUpdated += LayoutUpdated;
        CompositionTarget.Rendering += Rendering; // also keeps WPF drawing at every screen refresh, the worst case
        hooks.OperationStarted += Started;
        hooks.OperationCompleted += Completed;

        var dispatcher = window.Dispatcher;
        var list = Drive.Find<ThinScrollViewer>(window).First();
        bool stop = false;
        int frame = 0;
        var player = new Thread(() =>
        {
            var clock = Stopwatch.StartNew();
            for (long n = 0; !Volatile.Read(ref stop); n++)
            {
                while (clock.Elapsed.TotalSeconds < n / 120.0) Thread.Sleep(clock.Elapsed.TotalSeconds < n / 120.0 - 0.003 ? 1 : 0);
                dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                {
                    long at = Stopwatch.GetTimestamp();
                    bar.SetFrame(frame = (frame + 7) % 18000);
                    updates.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
                    if (scrolling) list.ScrollToVerticalOffset(frame * 3);
                });
            }
        }) { IsBackground = true };
        var typist = new Thread(() =>
        {
            var random = new Random(1);
            while (!Volatile.Read(ref stop))
            {
                Thread.Sleep(random.Next(20, 45));
                posted.Enqueue(Stopwatch.GetTimestamp());
                Drive.PostRaw(handle, Drive.WmKeyDown, 0x87); // F24: bound to nothing
            }
        }) { IsBackground = true };
        player.Start();
        typist.Start();
        await Task.Delay(300);
        also?.Invoke();
        await Task.Delay(seconds * 1000);
        hooks.OperationStarted -= Started;
        hooks.OperationCompleted -= Completed;
        Volatile.Write(ref stop, true);
        player.Join();
        typist.Join();
        await Task.Delay(100);

        source.RemoveHook(Hook);
        window.PreviewKeyDown -= Handler;
        bar.LayoutUpdated -= LayoutUpdated;
        CompositionTarget.Rendering -= Rendering;
        return new Result(name, [.. updates], [.. blocks], [.. keys], atHandler, layouts, updates.Count, renders);
    }

    /// <summary>Runs act and waits until the interface has settled: the longest single piece of work it caused, in ms.</summary>
    private static async Task<double> LongestBlock(Action act)
    {
        double longest = 0;
        long started = 0;
        var dispatcher = Dispatcher.CurrentDispatcher;
        void Started(object? s, DispatcherHookEventArgs e) => started = Stopwatch.GetTimestamp();
        void Completed(object? s, DispatcherHookEventArgs e)
        {
            if (started != 0) longest = Math.Max(longest, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        dispatcher.Hooks.OperationStarted += Started;
        dispatcher.Hooks.OperationCompleted += Completed;
        await dispatcher.InvokeAsync(act, DispatcherPriority.Normal);
        await Task.Delay(400); // layout, drawing, and a fade if there is one
        dispatcher.Hooks.OperationStarted -= Started;
        dispatcher.Hooks.OperationCompleted -= Completed;
        return longest;
    }

    public static double Percentile(double[] values, double share)
    {
        if (values.Length == 0) return double.NaN;
        var sorted = values.Order().ToArray();
        return sorted[(int)Math.Min(share * sorted.Length, sorted.Length - 1)];
    }

    private static void Print(Result r)
    {
        static string Line(double[] v) => $"avg {(v.Length == 0 ? 0 : v.Average()):0.000}  p95 {Percentile(v, 0.95):0.000}  p99 {Percentile(v, 0.99):0.000}  max {(v.Length == 0 ? 0 : v.Max()):0.000} ms  (n={v.Length})";
        Console.WriteLine($"  {r.Name}: {r.Updates} updates, {r.Layouts} layout passes, {r.Renders} drawn frames");
        Console.WriteLine($"    one SetFrame call:       {Line(r.UpdateMs)}");
        Console.WriteLine($"    any one piece of work:   {Line(r.BlockMs)}");
        Console.WriteLine($"    key posted to handled:   {Line(r.KeyMs)}; reached PreviewKeyDown: {r.KeysAtHandler}");
    }
}
