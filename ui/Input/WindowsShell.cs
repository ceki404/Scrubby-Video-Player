using System.Diagnostics;
using System.IO;
using System.Windows;
using FramePlayer.Core;
using Microsoft.Win32;

namespace FramePlayer.Ui;

/// <summary>The real Windows dialogs and File Explorer. The kit reaches them through delegates, so tests can replace them.</summary>
public static class WindowsShell
{
    /// <summary>Opens File Explorer with the file selected; without the file, its folder.</summary>
    public static void ShowFile(string path)
    {
        if (File.Exists(path)) Explorer($"/select,\"{path}\"");
        else if (Path.GetDirectoryName(path) is { } folder) ShowFolder(folder);
    }

    /// <summary>Opens a folder; one that does not exist yet opens its nearest parent.</summary>
    public static void ShowFolder(string path)
    {
        string? folder = path;
        while (folder != null && !Directory.Exists(folder)) folder = Path.GetDirectoryName(folder);
        if (folder != null) Explorer($"\"{folder}\"");
    }

    /// <summary>The Windows file dialog, filtered to videos. Null when cancelled.</summary>
    public static string? ChooseVideo(string? startFolder)
    {
        string patterns = string.Join(";", VideoFiles.Extensions.Select(e => "*" + e));
        var dialog = new OpenFileDialog { Filter = $"Videos|{patterns}|All files|*.*" };
        if (Directory.Exists(startFolder)) dialog.InitialDirectory = startFolder;
        return dialog.ShowDialog(ActiveWindow) == true ? dialog.FileName : null;
    }

    /// <summary>The Windows folder dialog. Null when cancelled.</summary>
    public static string? ChooseFolder(string? startFolder)
    {
        var dialog = new OpenFolderDialog();
        if (Directory.Exists(startFolder)) dialog.InitialDirectory = startFolder;
        return dialog.ShowDialog(ActiveWindow) == true ? dialog.FolderName : null;
    }

    private static Window? ActiveWindow => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);

    private static void Explorer(string arguments)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", arguments))?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { } // nothing useful to say
    }
}
