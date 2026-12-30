using System.Text.Json;
using System.Text.Json.Nodes;

namespace FramePlayer.Core;

/// <summary>What the app calls itself, everywhere a user can see it.</summary>
public static class AppInfo
{
    public const string Name = "Scrubby";
    /// <summary>major.minor.patch; also the exe's file version.</summary>
    public const string Version = "1.1.0";
    public const string Author = "ceki404";
    public const string GitHubUrl = "https://github.com/ceki404";
}

/// <summary>The folders used until the user chooses others.</summary>
public sealed record DefaultFolders(string Pictures, string Hdr, string Clips);

/// <summary>The real folders on this PC. Only the app itself uses these; tests pass their own.</summary>
public static partial class AppFolders
{
    /// <summary>%APPDATA%\Scrubby</summary>
    public static string Data => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.Name);

    /// <summary>%APPDATA%\FramePlayer: where version 0.9.0 kept its data. See DataMigration.</summary>
    public static string OldData => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FramePlayer");

    /// <summary>Pictures\Scrubby, wherever Windows keeps this user's Pictures folder.</summary>
    public static string DefaultPictures => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), AppInfo.Name);

    /// <summary>Pictures\Scrubby\HDR</summary>
    public static string DefaultHdr => Path.Combine(DefaultPictures, "HDR");

    /// <summary>Videos\Scrubby</summary>
    public static string DefaultClips => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), AppInfo.Name);

    public static DefaultFolders Defaults => new(DefaultPictures, DefaultHdr, DefaultClips);
}

/// <summary>The one-time move from version 0.9.0's data folder.</summary>
public static class DataMigration
{
    /// <summary>
    /// If the new data folder does not exist and the old one does, creates the new one with a copy of the liked shelf
    /// and the main window's position. Keys and all other settings start fresh. The old folder is only read, never
    /// changed. Call before opening any store. Returns whether the new folder was made from the old one; never throws.
    /// </summary>
    public static bool FromOldVersion(string oldDataFolder, string newDataFolder)
    {
        try
        {
            if (Directory.Exists(newDataFolder) || !Directory.Exists(oldDataFolder)) return false;
            Directory.CreateDirectory(newDataFolder);

            string liked = Path.Combine(oldDataFolder, "liked.json");
            if (File.Exists(liked)) File.Copy(liked, Path.Combine(newDataFolder, "liked.json"));

            if (OldSettings(Path.Combine(oldDataFolder, "settings.json")) is { } old)
            {
                var kept = new JsonObject();
                foreach (string name in new[] { "window", "windowMaximised" })
                    if (old[name] is { } value) kept[name] = value.DeepClone();
                if (kept.Count > 0) SafeFile.Write(Path.Combine(newDataFolder, "settings.json"), kept);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Directory.Exists(newDataFolder);
        }
    }

    /// <summary>Read by hand: SafeFile.Read would put a *.bad copy next to an unreadable file, and the old folder must stay as it is.</summary>
    private static JsonObject? OldSettings(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            byte[] bytes = File.ReadAllBytes(path);
            return JsonNode.Parse(bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes) as JsonObject;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
