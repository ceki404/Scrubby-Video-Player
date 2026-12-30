using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using FFmpeg.AutoGen;
using FramePlayer.Core;
using FramePlayer.Engine;
using FramePlayer.Testing;
using FramePlayer.Ui;

namespace FramePlayer;

static class Program
{
    static bool s_interactive = true;

    /// Scrubby.exe [video] [options]
    ///   --data-dir DIR (settings, likes, playlists, notes, tags, workspaces, saved frames and clips; default: the user's own folders),
    ///   --cache-mb N (buffer size, instead of the one in the settings), --software, --force-sdr, --one-device, --ffmpeg DIR
    ///   tests: --selftest | --formattest | --viewtest DIR | --reopen N | --dump FRAME PNG | --dump-via-back FRAME PNG   [--report FILE]
    ///   playback tests: --playtest | --playstep | --soundtest | --startanywhere | --stress OTHERVIDEO | --reopen-playing N | --no-sound-device
    ///   --labels FILE | --durations DIR
    ///   subtitle tests: --subtest DIR | --substep DIR; see Testing\SubTest.cs
    ///   buffer: --buffertest limits|storm|small|routine|all, --small-buffer (frame scrubbing off), --small-frames N (its size, for measuring), --pretend-card OWN_MB SHARED_MB
    ///   --apptest [PART]: checks in the real window; see Testing\AppTest.cs
    [STAThread]
    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail(e.ExceptionObject.ToString()!);
        try
        {
            if (args.Length > 0 && args[0] == "--apptest") return AppTestRunner.Run(args[1..]);
            if (args.Length > 0 && ClipTest.Is(args[0])) return ClipTest.Run(args, FindFFmpeg()); // clip saving: see Testing\ClipTest.cs
            string? path = null, appTest = null;
            string dataDir = AppFolders.Data;
            DefaultFolders folders = AppFolders.Defaults;
            bool ownData = true; // the user's real data folder
            string ffmpegDir = FindFFmpeg();
            long cacheMb = 0; // the default for the graphics card
            bool forceSdr = false, software = false, oneDevice = false, smallBuffer = false;
            (long, long)? pretendCard = null;
            (string Source, string Output)? clipMeanwhile = null;
            var tests = new TestHooks();
            for (int i = 0; i < args.Length; i++)
                switch (args[i])
                {
                    case "--data-dir":
                        dataDir = Path.GetFullPath(args[++i]);
                        folders = AppTestRunner.Folders(dataDir);
                        ownData = false;
                        break;
                    case "--apptest-part": appTest = args[++i]; break;
                    case "--ffmpeg": ffmpegDir = args[++i]; break;
                    case "--cache-mb": cacheMb = long.Parse(args[++i]); break;
                    case "--force-sdr": forceSdr = true; break;
                    case "--software": software = true; break;
                    case "--one-device": oneDevice = true; break;
                    case "--small-buffer": smallBuffer = true; break;
                    case "--small-frames": FrameCache.TestSmallFrames = int.Parse(args[++i]); break;
                    case "--pretend-card": pretendCard = (long.Parse(args[++i]) * 1048576, long.Parse(args[++i]) * 1048576); break;
                    case "--buffertest": tests.BufferTest = args[++i]; break;
                    case "--selftest": tests.SelfTest = true; break;
                    case "--formattest": tests.FormatTest = true; break;
                    case "--playtest": tests.PlayTest = true; break;
                    case "--playstep": tests.PlayStep = true; break;
                    case "--soundtest": tests.SoundTest = true; break;
                    case "--startanywhere": tests.StartAnywhere = true; break;
                    case "--stress": tests.StressOther = args[++i]; break;
                    case "--reopen-playing": (tests.Reopen, tests.ReopenPlaying) = (int.Parse(args[++i]), true); break;
                    case "--no-sound-device": SoundOutput.PickDevice = _ => null; break;
                    case "--labels": tests.LabelsPath = args[++i]; break;
                    case "--durations": tests.DurationsDir = args[++i]; break;
                    case "--viewtest": tests.ViewTestDir = args[++i]; break;
                    case "--reopen": tests.Reopen = int.Parse(args[++i]); break;
                    case "--report": tests.ReportPath = args[++i]; break;
                    case "--dump": tests.Dumps.Add((int.Parse(args[++i]), args[++i], false)); break;
                    case "--dump-via-back": tests.Dumps.Add((int.Parse(args[++i]), args[++i], true)); break;
                    case "--clip-meanwhile": clipMeanwhile = (args[++i], args[++i]); break; // save clips of SRC to OUT while another test runs
                    default: if (!SaveTest.TakeSwitch(args, ref i) && !SubTest.TakeSwitch(args, ref i) && !LoopTest.TakeSwitch(args, ref i) && !OptionsTest.TakeSwitch(args, ref i)) path = args[i]; break; // save, subtitle, loop and options tests
                }
            s_interactive = !tests.Any && appTest == null;
            if (path == null && tests.Any) throw new PlayerException("The tests need a video file.");

            if (path != null) path = Path.GetFullPath(path);
            OneInstance? instance = tests.Any ? null : OneInstance.Claim(dataDir, path);
            if (!tests.Any && instance == null) return 0; // the window that is already there has the file now

            ffmpeg.RootPath = ffmpegDir;
            DynamicallyLoadedBindings.Initialize();
            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_FATAL);
            Native.UsePreciseTimers();

            // The window's settings, read before the player starts: the buffer begins at the size stored there.
            SettingsStore? settings = null;
            if (!tests.Any)
            {
                if (ownData) DataMigration.FromOldVersion(AppFolders.OldData, dataDir); // once: likes and window place of 0.9.0
                settings = new SettingsStore(dataDir, folders);
            }
            long cacheBytes = cacheMb > 0 ? cacheMb * BufferPlan.Mb : settings?.Current.BufferGb is { } gb ? (long)(gb * BufferPlan.Gb) : 0;

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            Dispatcher ui = app.Dispatcher;
            // Input comes first: events wait until pending keys and mouse moves are handled.
            var player = new Player(action => ui.BeginInvoke(DispatcherPriority.Background, action),
                cacheBytes, software, forceSdr, oneDevice);
            if (pretendCard != null) { player.PretendCard(pretendCard); if (cacheBytes > 0) player.SetBuffer(cacheBytes); }
            player.SmallBuffer = smallBuffer;
            if (clipMeanwhile is { } clip) ClipTest.SaveMeanwhile(player, clip.Source, clip.Output);
            if (tests.Any)
            {
                RunBareWindow(app, player, tests, path!);
                return tests.Passed ? 0 : 1;
            }

            Theme.SetTextSize(settings!.Current.TextSize);
            Theme.Install(app);
            var window = new MainWindow(player, settings, dataDir);
            instance!.Listen(file => ui.BeginInvoke(() => window.Receive(file)));
            window.Closing += (_, _) => instance.Dispose();
            if (path != null) window.SourceInitialized += (_, _) => window.Open(path);
            AppTest? test = appTest == null ? null : new AppTest(window, player, appTest, dataDir);
            if (test != null) window.ContentRendered += (_, _) => test.Start();
            app.Run(window);
            return test == null || test.Passed ? 0 : 1;
        }
        catch (Exception e) { Fail(e is PlayerException ? e.Message : e.ToString()); return 1; }
    }

    /// The engine tests: only the video in a plain window.
    static void RunBareWindow(Application app, Player player, TestHooks tests, string path)
    {
        var window = new BareWindow(player) { WindowStartupLocation = WindowStartupLocation.Manual };
        // Always on the main monitor, so that results do not depend on where the mouse is.
        window.Left = Math.Max(0, (SystemParameters.PrimaryScreenWidth - window.Width) / 2);
        window.Top = Math.Max(0, (SystemParameters.PrimaryScreenHeight - window.Height) / 2);
        player.Failed += text => Fail(text);
        window.ContentRendered += (_, _) => tests.Start(window, path);
        window.SourceInitialized += (_, _) => player.Open(path);
        app.Run(window);
    }

    /// Say what went wrong: in a box when used by hand, on stderr always.
    public static void Fail(string text, bool fatal = true)
    {
        Console.Error.WriteLine(text);
        if (s_interactive) MessageBox.Show(text, AppInfo.Name);
        if (fatal) Environment.Exit(1);
    }

    /// In the package next to the app's DLLs; for a build in the source folder, the one in tools.
    static string FindFFmpeg()
    {
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "avcodec-62.dll"))) return AppContext.BaseDirectory;
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string candidate = Path.Combine(d.FullName, "tools", "ffmpeg", "bin");
            if (Directory.Exists(candidate)) return candidate;
        }
        return AppContext.BaseDirectory;
    }
}
