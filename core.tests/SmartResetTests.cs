using static FramePlayer.Core.Tests.T;
using K = FramePlayer.Core.ResetKind;
using P = FramePlayer.Core.ViewParts;
using V = FramePlayer.Core.ViewState;

namespace FramePlayer.Core.Tests;

/// <summary>
/// The view is played through like the window would: Press gives the view to show, user changes are made by hand
/// and reported.
/// </summary>
internal static class SmartResetTests
{
    private static readonly V Zoomed = new(2, 30, 40, 0);

    private sealed class Window(bool smart = true, V? start = null)
    {
        public readonly SmartReset Reset = new() { Enabled = smart };
        public V View = start ?? Zoomed;

        /// <summary>Presses a reset key; returns whether the earlier view came back.</summary>
        public bool Press(K key)
        {
            var answer = Reset.Press(key, View);
            View = answer.View;
            return answer.Restored;
        }

        public void Zoom(double scale, double panX, double panY) => User(View with { Scale = scale, PanX = panX, PanY = panY }, P.Zoom);
        public void Pan(double panX, double panY) => User(View with { PanX = panX, PanY = panY }, P.Pan);
        /// <summary>As the engine's RotateCw: the middle of the window stays where it is.</summary>
        public void Rotate() => User(View with { Rotation = (View.Rotation + 90) % 360, PanX = -View.PanY, PanY = View.PanX }, P.Rotation);

        private void User(V view, P parts)
        {
            View = view;
            Reset.UserChanged(parts);
        }
    }

    public static void Run()
    {
        void Case(string name, Action<Window> body) => Test("smart reset: " + name, () => body(new Window()));
        V fit = new(0, 0, 0, 0), centred = new(2, 0, 0, 0);

        Test("smart reset: the ordinary resets", () =>
        {
            var turned = new V(2, 30, 40, 90);
            Equal(new V(0, 0, 0, 90), SmartReset.Plain(K.Zoom, turned));
            Equal(new V(2, 0, 0, 90), SmartReset.Plain(K.Pan, turned));
            Equal(new V(0, 0, 0, 90), SmartReset.Plain(K.PanAndZoom, turned));
            Equal(new V(0, 0, 0, 0), SmartReset.Plain(K.All, turned));
        });
        Case("Remembers says whether the next press brings a view back", w =>
        {
            Equal((false, false), (w.Reset.Remembers(K.Pan), w.Reset.Remembers(K.Zoom)));
            w.Press(K.Pan);
            Equal((true, false), (w.Reset.Remembers(K.Pan), w.Reset.Remembers(K.Zoom)));
            w.Press(K.Pan);
            Equal(false, w.Reset.Remembers(K.Pan));
            w.Press(K.Pan);
            w.Zoom(3, 0, 0);
            Equal(false, w.Reset.Remembers(K.Pan));
        });
        Test("smart reset: switched off, every press is an ordinary reset", () =>
        {
            foreach (K key in Enum.GetValues<K>())
            {
                var w = new Window(smart: false, start: new V(2, 30, 40, 90));
                Equal((false, SmartReset.Plain(key, new V(2, 30, 40, 90))), (w.Press(key), w.View));
                Equal((false, SmartReset.Plain(key, new V(2, 30, 40, 90))), (w.Press(key), w.View));
            }
        });
        Case("E resets the zoom; E again brings it back, with the spot that was looked at", w =>
        {
            Equal((false, fit), (w.Press(K.Zoom), w.View));
            Equal((true, Zoomed), (w.Press(K.Zoom), w.View));
        });
        Case("after a restore the next press is a reset again, and so on", w =>
        {
            w.Press(K.Zoom); w.Press(K.Zoom);
            Equal((false, fit), (w.Press(K.Zoom), w.View));
            Equal((true, Zoomed), (w.Press(K.Zoom), w.View));
            Equal((false, fit), (w.Press(K.Zoom), w.View));
        });
        Case("E, zoom changed in between, E: an ordinary reset; then that zoom is the one that comes back", w =>
        {
            w.Press(K.Zoom);
            w.Zoom(3, 5, 6);
            Equal((false, fit), (w.Press(K.Zoom), w.View));
            Equal((true, new V(3, 5, 6, 0)), (w.Press(K.Zoom), w.View));
        });
        Case("E, panned in between, E: the zoom comes back, but not the old spot", w =>
        {
            w.Press(K.Zoom);
            w.Pan(7, 8);
            Equal((true, new V(2, 7, 8, 0)), (w.Press(K.Zoom), w.View));
        });
        Case("Q resets the pan; Q again brings it back", w =>
        {
            Equal((false, centred), (w.Press(K.Pan), w.View));
            Equal((true, Zoomed), (w.Press(K.Pan), w.View));
            Equal((false, centred), (w.Press(K.Pan), w.View));
        });
        Case("Q, panned in between, Q: an ordinary reset", w =>
        {
            w.Press(K.Pan);
            w.Pan(1, 2);
            Equal((false, centred), (w.Press(K.Pan), w.View));
            Equal((true, new V(2, 1, 2, 0)), (w.Press(K.Pan), w.View));
        });
        Case("Q, zoomed in between, Q: an ordinary reset (the old pan belongs to the old zoom)", w =>
        {
            w.Press(K.Pan);
            w.Zoom(4, 0, 0);
            Equal((false, new V(4, 0, 0, 0)), (w.Press(K.Pan), w.View));
            Equal((false, new V(4, 0, 0, 0)), (w.Press(K.Pan), w.View));
        });
        Case("W resets and restores pan and zoom together", w =>
        {
            Equal((false, fit), (w.Press(K.PanAndZoom), w.View));
            Equal((true, Zoomed), (w.Press(K.PanAndZoom), w.View));
        });
        Case("W needs both untouched: panned in between", w =>
        {
            w.Press(K.PanAndZoom);
            w.Pan(9, 9);
            Equal((false, fit), (w.Press(K.PanAndZoom), w.View));
            Equal((true, new V(0, 9, 9, 0)), (w.Press(K.PanAndZoom), w.View));
        });
        Case("W needs both untouched: zoomed in between", w =>
        {
            w.Press(K.PanAndZoom);
            w.Zoom(1.5, 0, 0);
            Equal((false, fit), (w.Press(K.PanAndZoom), w.View));
        });
        Test(@"smart reset: \ resets and restores zoom, pan and rotation", () =>
        {
            var w = new Window(start: new V(2, 30, 40, 270));
            Equal((false, fit), (w.Press(K.All), w.View));
            Equal((true, new V(2, 30, 40, 270)), (w.Press(K.All), w.View));
        });
        Test(@"smart reset: \ needs all three untouched", () =>
        {
            foreach (Action<Window> touch in new Action<Window>[] { w => w.Rotate(), w => w.Pan(1, 1), w => w.Zoom(3, 0, 0) })
            {
                var w = new Window(start: new V(2, 30, 40, 270));
                w.Press(K.All);
                touch(w);
                Equal((false, fit), (w.Press(K.All), w.View));
            }
        });
        Case("E, then Q, then E again: Q changed nothing, so E brings zoom and spot back", w =>
        {
            Equal((false, fit), (w.Press(K.Zoom), w.View));
            Equal((false, fit), (w.Press(K.Pan), w.View));
            Equal((true, Zoomed), (w.Press(K.Zoom), w.View));
            Equal((false, centred), (w.Press(K.Pan), w.View), "and Q has nothing remembered from its empty press");
        });
        Case("Q, then E, then E, then Q: a reset by another key counts as a change", w =>
        {
            Equal((false, centred), (w.Press(K.Pan), w.View));
            Equal((false, fit), (w.Press(K.Zoom), w.View));
            Equal((true, centred), (w.Press(K.Zoom), w.View));
            Equal((false, centred), (w.Press(K.Pan), w.View), "what Q remembered went when E changed the zoom");
        });
        Case("E, then W: W has nothing to do and remembers nothing; E still restores", w =>
        {
            w.Press(K.Zoom);
            Equal((false, fit), (w.Press(K.PanAndZoom), w.View));
            Equal((true, Zoomed), (w.Press(K.Zoom), w.View));
            Equal((false, fit), (w.Press(K.PanAndZoom), w.View));
            Equal((true, Zoomed), (w.Press(K.PanAndZoom), w.View), "now W reset something, so it restores");
        });
        Case("W, then E restores nothing of W's, and W's restore still works", w =>
        {
            w.Press(K.PanAndZoom);
            Equal((false, fit), (w.Press(K.Zoom), w.View));
            Equal((true, Zoomed), (w.Press(K.PanAndZoom), w.View));
        });
        Case("E, rotate, E: the zoom comes back and the spot has turned along", w =>
        {
            w.Press(K.Zoom);
            w.Rotate();
            Equal(new V(0, 0, 0, 90), w.View);
            Equal((true, new V(2, -40, 30, 90)), (w.Press(K.Zoom), w.View));
        });
        Case("the spot turns exactly as the picture did, for every number of turns", w =>
        {
            foreach (K key in new[] { K.Zoom, K.Pan, K.PanAndZoom })
                for (int turns = 1; turns <= 4; turns++)
                {
                    var straight = new Window();
                    for (int i = 0; i < turns; i++) straight.Rotate(); // where the spot is when only rotating

                    var reset = new Window();
                    reset.Press(key);
                    for (int i = 0; i < turns; i++) reset.Rotate();
                    Equal((true, straight.View), (reset.Press(key), reset.View), $"{key}, {turns} turns");
                }
        });
        Test(@"smart reset: E, then \ (which turns the picture back), then E", () =>
        {
            var w = new Window(start: new V(2, 30, 40, 90));
            w.Press(K.Zoom);
            Equal((false, fit), (w.Press(K.All), w.View));
            Equal((true, new V(2, 40, -30, 0)), (w.Press(K.Zoom), w.View), "zoom back, spot turned back with the picture");
            Equal((false, fit), (w.Press(K.All), w.View), @"E changed the zoom, so \ resets again");
        });
        Case("a press that changes nothing remembers nothing", w =>
        {
            w.View = fit;
            foreach (K key in Enum.GetValues<K>())
            {
                Equal((false, fit), (w.Press(key), w.View));
                Equal((false, fit), (w.Press(key), w.View));
            }
        });
        Case("another video forgets everything", w =>
        {
            foreach (K key in Enum.GetValues<K>())
            {
                w.View = new V(2, 30, 40, 90);
                w.Press(key);
                w.Reset.Forget();
                var after = w.View;
                Equal((false, SmartReset.Plain(key, after)), (w.Press(key), w.View), key.ToString());
            }
        });
        Case("switching the setting off forgets; setting it to what it already is does not", w =>
        {
            w.Press(K.Zoom);
            w.Reset.Enabled = true;
            Equal(true, w.Press(K.Zoom));
            w.Press(K.Zoom);
            w.Reset.Enabled = false;
            w.Reset.Enabled = true;
            Equal((false, fit), (w.Press(K.Zoom), w.View));
        });
    }
}
