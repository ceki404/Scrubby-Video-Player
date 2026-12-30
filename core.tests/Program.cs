using System.Diagnostics;
using System.Text;

namespace FramePlayer.Core.Tests;

/// <summary>Runs every test, one line each. Exit code 0 only if all pass. Works only inside core.tests\out.</summary>
internal static class T
{
    private static int _passed, _failed;
    public static string Tmp { get; private set; } = "";
    /// <summary>The core.tests folder.</summary>
    public static string Root { get; private set; } = "";

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args is ["--png-levels", .. var files]) { PngTests.Levels(files); return 0; }
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "FramePlayer.Core.Tests.csproj"))) root = Path.GetDirectoryName(root.TrimEnd('\\'))!;
        Root = root;
        Tmp = Path.Combine(root, "out", $"run-{Environment.ProcessId}");
        Directory.CreateDirectory(Tmp);
        var clock = Stopwatch.StartNew();
        try
        {
            LabelTests.Run();
            SaveTests.Run();
            PngTests.Run();
            SettingsTests.Run();
            KeyTests.Run();
            FolderTests.Run();
            ShelfTests.Run();
            AppTests.Run();
            PlaylistTests.Run();
            TagTests.Run();
            WorkspaceTests.Run();
            NoteTests.Run();
            PlayOrderTests.Run();
            SmartResetTests.Run();
            LoopTests.Run();
            BarTests.Run();
            IndexTests.Run();
        }
        finally
        {
            try { Directory.Delete(Tmp, true); }
            catch (Exception e) { Console.WriteLine($"note: could not clean {Tmp}: {e.Message}"); }
        }
        Console.WriteLine($"TOTAL: {_passed} passed, {_failed} failed, {clock.Elapsed.TotalSeconds:0.0} s");
        return _failed == 0 ? 0 : 1;
    }

    public static void Test(string name, Action body)
    {
        try
        {
            body();
            _passed++;
            Console.WriteLine($"ok    {name}");
        }
        catch (Exception e)
        {
            _failed++;
            Console.WriteLine($"FAIL  {name}\n      {e.Message}\n{e.StackTrace}");
        }
    }

    public static void Equal<V>(V expected, V actual, string what = "")
    {
        if (!EqualityComparer<V>.Default.Equals(expected, actual))
            throw new Exception($"{what} expected <{expected}> but was <{actual}>");
    }

    public static void True(bool condition, string what)
    {
        if (!condition) throw new Exception($"not true: {what}");
    }

    public static void Same<V>(IEnumerable<V> expected, IEnumerable<V> actual) =>
        Equal(string.Join(" | ", expected), string.Join(" | ", actual));

    public static void WaitFor(Func<bool> condition, string what, int ms = 8000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > ms) throw new Exception($"timed out waiting for: {what}");
            Thread.Sleep(10);
        }
    }

    /// <summary>A new empty folder for one test.</summary>
    public static string NewFolder(string name)
    {
        string path = Path.Combine(Tmp, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public static string NewFile(string folder, string name, string content = "x")
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, content);
        return path;
    }
}
