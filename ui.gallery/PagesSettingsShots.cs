using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>
/// Pictures of the settings window: every section and state in the dark and the light theme at 100 %, and one at
/// 150 %. --settings-shots writes them to ui.gallery\shots\settings.
/// </summary>
internal static class SettingsShots
{
    public static async Task Run(string folder, string dataFolder)
    {
        Motion.Override = false;
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        {
            string tag = theme.ToString().ToLowerInvariant();
            Theme.Apply(theme == AppTheme.Light ? ThemeKind.Light : ThemeKind.Dark, Theme.DefaultAccent);
            await RunOnce(Path.Combine(folder, tag), Path.Combine(dataFolder, "settings-" + tag), theme);
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        Console.WriteLine($"Pictures in {folder}");
    }

    private static async Task RunOnce(string folder, string dataFolder, AppTheme theme)
    {
        var store = SettingsDemo.NewStore(dataFolder);
        store.Update(s => s with { Theme = theme });
        Directory.CreateDirectory(store.Current.PicturesFolder);
        var keys = new KeyBindings(store);
        Tip.Keys = keys;

        async Task Shoot(string name, SettingsSection section, Func<SettingsDemo, Task>? set = null, FakePerformance? pc = null, double scale = 1)
        {
            store.Update(s => s with { LastSettingsSection = section });
            var demo = SettingsDemo.Open(store, keys, pc);
            demo.Window.Activate();
            if (set != null) await set(demo);
            Drive.Pump();
            await Task.Delay(150);
            var content = (FrameworkElement)demo.Window.Content;
            var (width, height) = (content.ActualWidth, content.ActualHeight);
            if (scale == 1) Drive.Save(Drive.Photo(demo.Window, width, height, 1), Path.Combine(folder, name + ".png"));
            else
            {
                demo.Window.Content = null; // laid out anew at that scaling
                Drive.Save(Drive.Picture(content, width, height, scale), Path.Combine(folder, name + ".png"));
            }
            demo.Window.CloseNow();
            Drive.Pump();
        }
        static Task Do(Action act)
        {
            act();
            return Task.CompletedTask;
        }
        static T View<T>(SettingsDemo d) where T : SectionView => (T)d.Window.View(d.Window.Section);

        await Shoot("01-playback", SettingsSection.Playback);
        await Shoot("02-appearance", SettingsSection.Appearance);
        await Shoot("02-appearance-150", SettingsSection.Appearance, scale: 1.5);
        await Shoot("03-appearance-tags", SettingsSection.Appearance, d => Do(() =>
        {
            store.Update(s => s with { Tags = s.Tags.WithCount(8).WithName(1, "Slow motion").WithName(2, "A name of twenty-four ch") });
            d.Window.ScrollArea.ScrollToEnd();
        }));
        store.Update(s => s with { Tags = TagSet.Default });
        // The text at its largest.
        Theme.SetTextSize(150);
        store.Update(s => s with { TextSize = 150 });
        foreach (var section in Enum.GetValues<SettingsSection>()) await Shoot($"02-text-150-{section}", section);
        store.Update(s => s with { WorkspacesOn = true });
        await Shoot("02-text-150-workspaces", SettingsSection.Saving, d => Do(d.Window.OpenWorkspaces));
        store.Update(s => s with { WorkspacesOn = false, TextSize = 100 });
        Theme.SetTextSize(100);
        await Shoot("04-tag-colours", SettingsSection.Appearance, async d =>
        {
            d.Window.ScrollArea.ScrollToEnd();
            Drive.Pump();
            var button = View<AppearanceSection>(d).TagRows[1].ColourButton;
            button.Focus();
            button.IsOpen = true;
            Drive.Pump();
            await Task.Delay(150);
            Drive.Key(button, Key.Right);
            var list = button.PopupContent;
            Drive.Save(Drive.Photo(list, list.ActualWidth, list.ActualHeight, 1), Path.Combine(folder, "04-tag-colours-list.png"));
        });
        store.Update(s => s with { Tags = TagSet.Default });

        await Shoot("05-bar-setup", SettingsSection.Appearance, d => Do(d.Window.OpenBarSetup));
        await Shoot("06-bar-setup-would-remove", SettingsSection.Appearance, d => Do(() => { d.Window.OpenBarSetup(); d.Window.BarPage.Point(BarPart.ClipOptions); }));
        await Shoot("07-bar-setup-would-add", SettingsSection.Appearance, d => Do(() => { d.Window.OpenBarSetup(); d.Window.BarPage.Point(BarPart.FrameStamp); }));
        store.Update(s => s with { Bar = new BarParts(false, false, false, true) });
        await Shoot("08-bar-setup-scrubbing-off", SettingsSection.Appearance, d => Do(() => { d.Window.OpenBarSetup(); d.Window.BarPage.Point(BarPart.FrameStamp); }));
        await Shoot("09-performance-scrubbing-off", SettingsSection.Performance);
        await Shoot("10-keys-mouse-pan-zoom-off", SettingsSection.KeyboardShortcuts, d => Do(d.Window.ScrollArea.ScrollToEnd));
        store.Update(s => s with { Bar = BarParts.Default });

        await Shoot("11-performance", SettingsSection.Performance);
        await Shoot("12-performance-past-safe", SettingsSection.Performance, async d =>
        {
            Drive.Key(View<PerformanceSection>(d).Slider, Key.End);
            await Task.Delay(400);
        });
        store.Update(s => s with { BufferGb = null });
        await Shoot("13-performance-test-running", SettingsSection.Performance, d => Do(() =>
        {
            d.Pc.Manual = true;
            Drive.Click(View<PerformanceSection>(d).RunButton);
            d.Pc.Report(0.35, 2);
            d.Window.ScrollArea.ScrollToVerticalOffset(150);
        }));
        await Shoot("14-performance-result", SettingsSection.Performance, d => Do(() =>
        {
            d.Pc.Manual = true;
            Drive.Click(View<PerformanceSection>(d).RunButton);
            d.Pc.Finish();
            Drive.Pump();
            d.Window.ScrollArea.ScrollToVerticalOffset(150);
        }));
        await Shoot("15-performance-result-late-in-use", SettingsSection.Performance, d => Do(() =>
        {
            (d.Pc.Manual, d.Pc.Outcome) = (true, FakeTest.NoCleanSize);
            store.Update(s => s with { BufferGb = 6 });
            Drive.Click(View<PerformanceSection>(d).RunButton);
            d.Pc.Finish();
            Drive.Pump();
            d.Window.ScrollArea.ScrollToVerticalOffset(150);
        }));
        store.Update(s => s with { BufferGb = null });
        await Shoot("16-performance-test-failed", SettingsSection.Performance, d => Do(() =>
        {
            (d.Pc.Manual, d.Pc.Outcome) = (true, FakeTest.Fails);
            Drive.Click(View<PerformanceSection>(d).RunButton);
            d.Pc.Finish();
            Drive.Pump();
            d.Window.ScrollArea.ScrollToVerticalOffset(150);
        }));
        await Shoot("17-performance-chart", SettingsSection.Performance, d => Do(d.Window.ScrollArea.ScrollToEnd));
        await Shoot("18-performance-4gb-no-video", SettingsSection.Performance, pc: NoVideo(FakePerformance.Card4()));
        await Shoot("19-performance-shared-memory", SettingsSection.Performance, pc: FakePerformance.Shared());
        await Shoot("20-performance-other-card-chart", SettingsSection.Performance, d => Do(d.Window.ScrollArea.ScrollToEnd), FakePerformance.Odd());

        await Shoot("21-saving", SettingsSection.Saving, async d => await Task.WhenAll(View<SavingSection>(d).Folders.Select(f => f.Checking)));
        string pictures = store.Current.PicturesFolder;
        store.Update(s => s with { PicturesFolder = @"Q:\Not there\Video stills from the summer holiday\Frames that I want to keep" });
        await Shoot("22-saving-folder-missing", SettingsSection.Saving, async d => await Task.WhenAll(View<SavingSection>(d).Folders.Select(f => f.Checking)));
        store.Update(s => s with { PicturesFolder = pictures });

        await Shoot("22b-workspaces", SettingsSection.Saving, d => Do(() =>
        {
            store.Update(s => s with { WorkspacesOn = true });
            d.Window.OpenWorkspaces();
            var page = d.Window.WorkspacesPage!;
            Drive.Click(page.AddButton);
            page.NameField.Text = "Work";
            Drive.Click(page.IconButtons.First(b => b.Label == "Work"));
            Drive.Click(page.HasColour);
        }));
        store.Update(s => s with { WorkspacesOn = false });

        await Shoot("23-keys", SettingsSection.KeyboardShortcuts);
        await Shoot("24-keys-listening", SettingsSection.KeyboardShortcuts, d => Do(() =>
        {
            var line = View<KeysSection>(d).Line(PlayerAction.SkipBack);
            line.StartListening();
            line.Press(0x11, KeyModifiers.Ctrl);
        }));
        await Shoot("25-keys-changed-and-clash", SettingsSection.KeyboardShortcuts, d => Do(() => Change(View<KeysSection>(d), clash: true)));
        await Shoot("26-keys-refused", SettingsSection.KeyboardShortcuts, d => Do(() =>
        {
            var keysView = View<KeysSection>(d);
            keysView.Edit(() => keysView.Draft.Set(PlayerAction.Repeat, new KeyCombo('T')));
            d.Window.ScrollArea.ScrollToVerticalOffset(250);
            var line = keysView.Line(PlayerAction.NextFrame);
            line.StartListening();
            line.Press('N', KeyModifiers.Ctrl);
        }));
        await Shoot("27-keys-scrub-clash", SettingsSection.KeyboardShortcuts, d => Do(() =>
        {
            var keysView = View<KeysSection>(d);
            keysView.Edit(() => keysView.Draft.Set(PlayerAction.Mute, new KeyCombo('D', KeyModifiers.Ctrl)));
            keysView.Edit(() => keysView.Draft.Set(PlayerAction.PlayPause, new KeyCombo(0x22, KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift)));
            d.Window.ScrollArea.ScrollToVerticalOffset(250);
        }));
        await Shoot("28-keys-mouse", SettingsSection.KeyboardShortcuts, d => Do(d.Window.ScrollArea.ScrollToEnd));
        await Shoot("29-keys-question-save", SettingsSection.KeyboardShortcuts, d => Do(() =>
        {
            Change(View<KeysSection>(d), clash: false);
            d.Window.Open(SettingsSection.Playback);
        }));
        await Shoot("30-keys-question-clash", SettingsSection.KeyboardShortcuts, d => Do(() =>
        {
            Change(View<KeysSection>(d), clash: true);
            d.Window.Open(SettingsSection.Playback);
        }));

        await Shoot("31-about", SettingsSection.About);
        await Shoot("32-search-results", SettingsSection.Playback, d => Do(() => d.Window.Search.Text = "hdr"));
        await Shoot("33-search-keys", SettingsSection.Playback, d => Do(() => d.Window.Search.Text = "reset"));
        await Shoot("34-search-nothing", SettingsSection.Playback, d => Do(() => d.Window.Search.Text = "pan xylophone"));
        await Shoot("35-search-result-opened", SettingsSection.Playback, d => Do(() =>
        {
            d.Window.Search.Text = "buffer";
            Drive.Pump();
            d.Window.OpenResult(SettingsIndex.Line(SettingId.BufferTest));
            Drive.Pump();
        }));
        await Shoot("36-search-result-row", SettingsSection.Playback, d => Do(() =>
        {
            d.Window.OpenResult(SettingsIndex.Line(SettingId.StandardDepth));
            Drive.Pump();
        }));
        store.Flush();

        static FakePerformance NoVideo(FakePerformance pc)
        {
            pc.HasVideo = false;
            return pc;
        }
        static void Change(KeysSection view, bool clash)
        {
            view.Edit(() => view.Draft.Set(PlayerAction.SkipBack, new KeyCombo('Z')));
            view.Edit(() => view.Draft.Clear(PlayerAction.NextVideo));
            view.Edit(() => view.Draft.Set(PlayerAction.Repeat, new KeyCombo('T', KeyModifiers.Shift)));
            if (clash) view.Edit(() => view.Draft.Set(PlayerAction.SkipForward, new KeyCombo(0x20)));
        }
    }
}
