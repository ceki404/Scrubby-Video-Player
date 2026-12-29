using System.IO;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>Made-up videos: a 5-minute 60 fps timeline and folders of tiny files that only have the right names.</summary>
internal static class Dummy
{
    public static FrameTimeline Video { get; } = FrameTimeline.ConstantRate(18_000, 60, 1);

    /// <summary>Starts empty every time. Only ever used below the gallery's own data folder.</summary>
    public static string FreshFolder(params string[] parts)
    {
        string folder = Path.Combine(parts);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>The three save folders of a settings store below its own folder.</summary>
    public static DefaultFolders Folders(string folder) =>
        new(Path.Combine(folder, "Pictures", "Scrubby"), Path.Combine(folder, "Pictures", "Scrubby", "HDR"), Path.Combine(folder, "Videos", "Scrubby"));

    /// <summary>Gives the action this key and saves, as the Keyboard shortcuts section would; an action that had the key loses it. Null: no key.</summary>
    public static void Rebind(KeyBindings keys, PlayerAction action, KeyCombo? combo)
    {
        KeyDraft draft = keys.StartDraft();
        draft.Clear(action);
        foreach (var other in PlayerActions.All) if (combo != null && draft[other.Action] == combo) draft.Clear(other.Action);
        if (combo is { } key) draft.Set(action, key);
        keys.Save(draft);
    }

    public static string Make(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, name);
        return path;
    }

    /// <summary>A duration that depends only on the name, so it can be checked.</summary>
    public static TimeSpan? DurationOf(string path)
    {
        int sum = 0;
        foreach (char c in Path.GetFileName(path)) sum = (sum * 31 + c) % 5000;
        return TimeSpan.FromSeconds(sum + 5);
    }
}
