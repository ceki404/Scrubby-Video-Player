using System.IO;
using System.Windows;

namespace FramePlayer.Ui.Gallery;

internal static class Program
{
    /// <summary>
    /// No mode: the gallery window. --shots DIR: pictures of every control. --test: automated checks, exit code 0 only
    /// when all pass. --perf: only the timing part, longer. Options: --data-dir DIR (default ui.gallery\out\gallery),
    /// --fonts DIR (to try the fallback fonts).
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string temp = Path.Combine(ProjectFolder(), "out");
        string data = Path.GetFullPath(Option("--data-dir") ?? Path.Combine(temp, "gallery"));

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Install(app, Option("--fonts"));
        int exit = 0;
        app.Startup += async (_, _) =>
        {
            try
            {
                if (args.Contains("--shots")) await Shots.Run(Path.GetFullPath(Option("--shots") ?? "shots"), Path.Combine(temp, "shots-data"));
                else if (args.Contains("--side-shots")) await SideShots.Run(Path.Combine(ProjectFolder(), "shots", "side"), Path.Combine(temp, "shots-data"));
                else if (args.Contains("--settings-shots")) await SettingsShots.Run(Path.Combine(ProjectFolder(), "shots", "settings"), Path.Combine(temp, "shots-data"));
                else if (args.Contains("--test")) exit = await Checks.Run(Path.Combine(temp, "test"), Option("--only"));
                else if (args.Contains("--perf")) await Perf.Run(Path.Combine(temp, "perf"), 20, null);
                else
                {
                    app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                    app.MainWindow = new GalleryWindow(data);
                    app.MainWindow.Show();
                    return;
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"FAILED: {e}");
                exit = 2;
            }
            app.Shutdown();
        };
        app.Run();
        return exit;
    }

    /// <summary>The ui.gallery folder, found from the build output below it.</summary>
    internal static string ProjectFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "FramePlayer.Ui.Gallery.csproj"))) return folder.FullName;
        return AppContext.BaseDirectory;
    }
}
