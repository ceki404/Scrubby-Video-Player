using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FramePlayer.Ui.Gallery;

/// <summary>
/// The base controls to click through: the pages at the left (the search field filters them), the chosen page at the
/// right. Theme and accent switch while it is open, to see that everything follows.
/// </summary>
internal sealed class PagesWindow : Window
{
    private readonly Border _page = new();
    private readonly TextBlock _title = Pages.Text("", "title");
    private readonly Block _list = new() { Title = "Pages" };
    private readonly SearchField _search = new() { Placeholder = "Search pages" };
    private readonly Switch _light = new() { IsOn = !Theme.IsDark };
    private readonly AccentPicker _accents = new() { Selected = Theme.Accent };

    public PagesWindow()
    {
        Title = "Base controls";
        (Width, Height, MinWidth, MinHeight) = (1180, 900, 760, 480);
        SetResourceReference(BackgroundProperty, "bg");
        SetResourceReference(StyleProperty, "surface");
        SourceInitialized += (_, _) => Theme.FitWindow(this);

        foreach (var page in Pages.All)
        {
            var row = new Row { Title = page.Title, ShowsChevron = true, IsClickable = true, Tag = page };
            row.Click += (_, _) => Show(page);
            _list.Rows.Add(row);
        }
        _search.TextChanged += (_, _) =>
        {
            foreach (Row row in _list.Rows) row.Visibility = row.Title.Contains(_search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        };
        _light.Toggled += (_, _) => Theme.Apply(_light.IsOn ? ThemeKind.Light : ThemeKind.Dark);
        _accents.SelectionChanged += (_, _) => Theme.Apply(Theme.Current, _accents.Selected);
        var look = new Block { Title = "Appearance", Rows = { new Row { Title = "Light theme", Trailing = _light }, _accents }, Margin = new Thickness(0, Metrics.Space5, 0, Metrics.Space5) };
        var left = new ThinScrollViewer { Width = 340, Content = new StackPanel { Margin = new Thickness(Metrics.Space4), Children = { _search, look, _list } } };
        DockPanel.SetDock(left, Dock.Left);
        _title.Margin = new Thickness(Metrics.Space5, Metrics.Space4, Metrics.Space5, 0);
        DockPanel.SetDock(_title, Dock.Top);
        Content = new DockPanel { Children = { left, _title, new ThinScrollViewer { Content = _page } } };
        Show(Pages.All[0]);
    }

    internal SearchField Search => _search;
    internal Block List => _list;
    internal Switch LightSwitch => _light;
    internal AccentPicker Accents => _accents;
    internal string ShownTitle => _title.Text;

    private void Show(Page page)
    {
        _title.Text = page.Title;
        var content = page.Build();
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.VerticalAlignment = VerticalAlignment.Top;
        content.Width = page.Width;
        _page.Child = content;
    }

    /// <summary>Esc closes, unless the search field used it to clear itself.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }
}
