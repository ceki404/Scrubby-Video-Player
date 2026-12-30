using System.Collections.Concurrent;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

internal static class FolderTests
{
    public static void Run()
    {
        Test("durations: format", () => Same(["0:00", "0:42", "0:59", "12:05", "1:02:14", "26:00:00", "", ""],
            new TimeSpan?[]
            {
                TimeSpan.Zero, new(0, 0, 42), TimeSpan.FromSeconds(59.99), new(0, 12, 5), new(1, 2, 14), new(26, 0, 0), null, new(-1),
            }.Select(VideoFiles.FormatDuration)));
        Test("folder: extensions in any case", () =>
        {
            foreach (string yes in new[] { "a.MOV", "a.mp4", "a.MkV", "a.m2ts", @"C:\x\a.webm" }) True(VideoFiles.IsVideo(yes), yes);
            foreach (string no in new[] { "a.jpg", "a.png", "mov", "a.mov.txt", "a", "a.aae" }) True(!VideoFiles.IsVideo(no), no);
        });

        Test("folder: natural order, only videos, the open one marked", () =>
        {
            string dir = NewFolder("list");
            foreach (string n in new[] { "IMG_10.MOV", "IMG_9.mov", "img_2.mp4", "notes.txt", "IMG_9.jpg", "IMG_100.mkv" }) NewFile(dir, n);
            Directory.CreateDirectory(Path.Combine(dir, "folder.mov"));
            File.SetAttributes(NewFile(dir, "hidden.mov"), FileAttributes.Hidden);
            using var list = new FolderVideoList();
            list.SetOpenVideo(Path.Combine(dir, "img_9.MOV"));
            WaitFor(() => list.Items.Count > 0, "list");
            Same(["img_2.mp4", "IMG_9.mov*", "IMG_10.MOV", "IMG_100.mkv"], Show(list));
            list.SetOpenVideo(Path.Combine(dir, "IMG_10.MOV"));
            WaitFor(() => Show(list).Contains("IMG_10.MOV*"), "new mark");
            Equal(1, list.Items.Count(i => i.IsOpen));
            list.SetOpenVideo(NewFile(dir, "odd.xyz"));
            WaitFor(() => Show(list).Contains("odd.xyz*"), "open file with unknown extension is listed");
            list.SetOpenVideo(null);
            WaitFor(() => list.Items.Count == 0, "empty without a video");
        });
        Test("folder: follows create, rename and delete with one event each", () =>
        {
            string dir = NewFolder("live"), a = NewFile(dir, "a.mov");
            using var list = new FolderVideoList();
            var events = new ConcurrentQueue<IReadOnlyList<FolderVideo>>();
            list.Changed += (_, items) => events.Enqueue(items);
            list.SetOpenVideo(a);
            WaitFor(() => events.Count == 1, "first list");

            for (int i = 0; i < 20; i++) NewFile(dir, $"b{i}.mov");
            WaitFor(() => list.Items.Count == 21, "20 new files");
            True(events.Count <= 3, $"events are bundled (was {events.Count})");
            Thread.Sleep(600);
            int before = events.Count;

            File.Move(Path.Combine(dir, "b7.mov"), Path.Combine(dir, "c.mov"));
            WaitFor(() => Show(list).Contains("c.mov") && !Show(list).Contains("b7.mov"), "rename");
            File.Move(a, Path.Combine(dir, "z.mov"));
            WaitFor(() => Show(list).Contains("z.mov*"), "mark follows the renamed open file");
            Equal(Path.Combine(dir, "z.mov"), list.OpenPath);
            File.Delete(Path.Combine(dir, "c.mov"));
            WaitFor(() => !Show(list).Contains("c.mov"), "delete");
            NewFile(dir, "readme.txt");
            Thread.Sleep(600);
            Equal(before + 3, events.Count, "events");
            Same(Show(list), events.Last().Select(Show));
        });
        Test("folder: survives the folder being deleted, coming back, and being moved", () =>
        {
            string dir = NewFolder("gone"), a = NewFile(dir, "a.mov");
            using var list = new FolderVideoList();
            list.SetOpenVideo(a);
            WaitFor(() => list.Items.Count == 1, "list");
            Directory.Delete(dir, true);
            WaitFor(() => list.Items.Count == 0, "empty after delete");
            NewFile(NewFolder("gone"), "a.mov");
            WaitFor(() => list.Items.Count == 1, "back");
            NewFile(dir, "b.mov");
            WaitFor(() => list.Items.Count == 2, "live again");
            Thread.Sleep(300);
            // Windows refuses the move while the list happens to be reading the folder: try again for a moment.
            for (int tries = 0; ; tries++)
                try { Directory.Move(dir, dir + "2"); break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 20) { Thread.Sleep(100); }
            WaitFor(() => list.Items.Count == 0, "empty after move");
        });

        Test("durations: one at a time, reported, cached, read again after a change", () =>
        {
            string dir = NewFolder("dur");
            var files = Enumerable.Range(1, 5).Select(i => NewFile(dir, $"{i}.mov")).ToList();
            var reads = new ConcurrentQueue<string>();
            var results = new ConcurrentQueue<DurationResult>();
            int now = 0, most = 0;
            using var queue = new DurationQueue((path, _) =>
            {
                most = Math.Max(most, Interlocked.Increment(ref now));
                reads.Enqueue(path);
                Thread.Sleep(5);
                Interlocked.Decrement(ref now);
                return path.EndsWith("3.mov") ? throw new InvalidDataException() : TimeSpan.FromSeconds(42);
            });
            queue.DurationRead += (_, r) => results.Enqueue(r);
            queue.SetWanted(files);
            WaitFor(() => results.Count == 5, "5 results");
            Same(files, reads);
            Equal(1, most, "at once");
            Equal(TimeSpan.FromSeconds(42), queue.Get(files[0].ToUpperInvariant()));
            Equal(null, queue.Get(files[2]), "unreadable");
            queue.SetWanted(files);
            Thread.Sleep(150);
            Equal(5, reads.Count, "nothing read twice");
            File.AppendAllText(files[1], "more");
            queue.SetWanted(files);
            WaitFor(() => results.Count == 6, "changed file");
            Equal(files[1], reads.Last());
        });
        Test("durations: pause stops the current read, resume finishes everything", () =>
        {
            string dir = NewFolder("pause");
            var files = Enumerable.Range(1, 3).Select(i => NewFile(dir, $"{i}.mov")).ToList();
            var reads = new ConcurrentQueue<string>();
            var results = new ConcurrentQueue<DurationResult>();
            bool slow = true;
            using var queue = new DurationQueue((path, cancel) =>
            {
                reads.Enqueue(path);
                if (Volatile.Read(ref slow)) cancel.WaitHandle.WaitOne();
                cancel.ThrowIfCancellationRequested();
                return TimeSpan.FromSeconds(1);
            });
            queue.DurationRead += (_, r) => results.Enqueue(r);
            queue.SetWanted(files);
            WaitFor(() => reads.Count == 1, "first read started");
            queue.Pause();
            Thread.Sleep(200);
            Equal((1, 0), (reads.Count, results.Count), "while paused");
            Volatile.Write(ref slow, false);
            queue.Resume();
            WaitFor(() => results.Count == 3, "all after resume");
            Same(files, results.Select(r => r.Path));
        });
        Test("durations: the folder list feeds the queue, also when a file finishes copying", () =>
        {
            string dir = NewFolder("feed"), a = NewFile(dir, "a.mov");
            using var queue = new DurationQueue((path, _) => TimeSpan.FromSeconds(new FileInfo(path).Length));
            using var list = new FolderVideoList(queue);
            list.SetOpenVideo(a);
            WaitFor(() => queue.Get(a) == TimeSpan.FromSeconds(1), "first");
            File.AppendAllText(a, "yy");
            WaitFor(() => queue.Get(a) == TimeSpan.FromSeconds(3), "after growing");
        });
    }

    private static List<string> Show(FolderVideoList list) => list.Items.Select(Show).ToList();
    private static string Show(FolderVideo v) => v.Name + (v.IsOpen ? "*" : "");
}
