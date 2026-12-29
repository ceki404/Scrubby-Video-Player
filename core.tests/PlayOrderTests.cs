using static FramePlayer.Core.Tests.T;
using R = FramePlayer.Core.RepeatMode;

namespace FramePlayer.Core.Tests;

internal static class PlayOrderTests
{
    public static void Run()
    {
        string[] list = [@"C:\v\a.mov", @"C:\v\b.mov", @"C:\v\c.mov"];
        string a = list[0], b = list[1], c = list[2];

        Test("play order: the Repeat button goes off, one video, whole list, off", () =>
        {
            Same([R.One, R.All, R.Off], new[] { R.Off, R.One, R.All }.Select(m => m.Next()));
            Equal(R.Off, default(R));
        });
        Test("play order: the three kinds of list", () =>
        {
            Equal((PlaySourceKind.Folder, null), (PlaySource.Folder.Kind, PlaySource.Folder.PlaylistId));
            Equal((PlaySourceKind.Liked, null), (PlaySource.Liked.Kind, PlaySource.Liked.PlaylistId));
            Equal((PlaySourceKind.Playlist, "p1"), (PlaySource.Playlist("p1").Kind, PlaySource.Playlist("p1").PlaylistId));
            Equal(PlaySource.Folder, default(PlaySource));
            True(PlaySource.Playlist("p1") == PlaySource.Playlist("p1") && PlaySource.Playlist("p1") != PlaySource.Playlist("p2"), "compared by ID");
        });
        Test("play order: previous and next stop at the ends", () =>
        {
            foreach (var repeat in new[] { R.Off, R.One })
            {
                Equal((null, b), (PlayOrder.Previous(list, a, repeat), PlayOrder.Next(list, a, repeat)));
                Equal((a, c), (PlayOrder.Previous(list, b, repeat), PlayOrder.Next(list, b, repeat)));
                Equal((b, null), (PlayOrder.Previous(list, c, repeat), PlayOrder.Next(list, c, repeat)));
            }
        });
        Test("play order: with the whole list repeating they wrap around", () =>
        {
            Equal((c, b), (PlayOrder.Previous(list, a, R.All), PlayOrder.Next(list, a, R.All)));
            Equal((b, a), (PlayOrder.Previous(list, c, R.All), PlayOrder.Next(list, c, R.All)));
            Equal((b, b), (PlayOrder.Previous([a, b], a, R.All), PlayOrder.Next([a, b], a, R.All)));
        });
        Test("play order: nowhere to go from a video that is alone, not in the list, or not open", () =>
        {
            foreach (var repeat in new[] { R.Off, R.One, R.All })
            {
                Equal((null, null), (PlayOrder.Previous([a], a, repeat), PlayOrder.Next([a], a, repeat)));
                Equal((null, null), (PlayOrder.Previous(list, @"C:\v\other.mov", repeat), PlayOrder.Next(list, @"C:\v\other.mov", repeat)));
                Equal((null, null), (PlayOrder.Previous(list, null, repeat), PlayOrder.Next(list, null, repeat)));
                Equal((null, null), (PlayOrder.Previous([], a, repeat), PlayOrder.Next([], a, repeat)));
            }
            Equal(c, PlayOrder.Next(list, @"c:\V\B.MOV", R.Off), "capital letters do not matter");
        });
        Test("play order: what happens when a video ends", () =>
        {
            foreach (string video in list) Equal(new VideoEnd(EndAction.Stop), PlayOrder.AtEnd(list, video, R.Off));
            foreach (string video in list) Equal(new VideoEnd(EndAction.Restart), PlayOrder.AtEnd(list, video, R.One));
            Equal(new VideoEnd(EndAction.OpenNext, b), PlayOrder.AtEnd(list, a, R.All));
            Equal(new VideoEnd(EndAction.OpenNext, c), PlayOrder.AtEnd(list, b, R.All));
            Equal(new VideoEnd(EndAction.OpenNext, a), PlayOrder.AtEnd(list, c, R.All), "after the last one, the first");
            Equal(new VideoEnd(EndAction.Restart), PlayOrder.AtEnd([a], a, R.All), "a list of one repeats it");
            Equal(new VideoEnd(EndAction.Restart), PlayOrder.AtEnd(list, @"C:\v\other.mov", R.All));
            Equal(new VideoEnd(EndAction.Stop), PlayOrder.AtEnd([], a, R.Off));
        });
        Test("play order: missing files in the liked list and in a playlist are skipped", () =>
        {
            string dir = NewFolder("order"), data = Path.Combine(dir, "data");
            string[] files = [.. new[] { "1.mov", "2.mov", "3.mov", "4.mov" }.Select(n => NewFile(dir, n))];
            using var shelf = new LikedShelf(data);
            using var playlists = new PlaylistStore(data);
            var best = playlists.Create("Best")!;
            foreach (string file in files)
            {
                shelf.Like(file);
                playlists.Add(best.Id, file);
            }
            File.Delete(files[1]);
            File.Delete(files[3]);
            shelf.RecheckAsync().GetAwaiter().GetResult();
            playlists.RecheckAsync().GetAwaiter().GetResult();

            var liked = PlayOrder.Paths(shelf.Items); // newest like first
            Same([files[2], files[0]], liked);
            Equal((files[0], null), (PlayOrder.Next(liked, files[2], R.Off), PlayOrder.Previous(liked, files[2], R.Off)));

            var inPlaylist = PlayOrder.Paths(playlists.Find(best.Id)!.Videos); // the order added
            Same([files[0], files[2]], inPlaylist);
            Equal(files[2], PlayOrder.Next(inPlaylist, files[0], R.Off));
            Equal(null, PlayOrder.Next(inPlaylist, files[2], R.Off));
            Equal(new VideoEnd(EndAction.OpenNext, files[0]), PlayOrder.AtEnd(inPlaylist, files[2], R.All));
        });
    }
}
