using LinkVault.Core;
using LinkVault.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace LinkVault;

public sealed partial class MainWindow : Window
{
    readonly AppState S = AppState.Instance;
    readonly DashboardView _dashboard;
    readonly RelocateView _relocate;
    readonly CleanerView _cleaner;
    Tab _current = Tab.Dashboard;

    public MainWindow()
    {
        InitializeComponent();
        Title = "LinkVault";
        AppWindow.Resize(new SizeInt32(1180, 800));

        try
        {
            SystemBackdrop = new MicaBackdrop();
        }
        catch (Exception)
        {
            // Mica is unavailable on older builds; the theme background is used instead
        }

        _dashboard = new DashboardView(S);
        _relocate = new RelocateView(S);
        _cleaner = new CleanerView(S);
        foreach (var view in new FrameworkElement[] { _dashboard, _relocate, _cleaner })
        {
            view.Visibility = Visibility.Collapsed;
            ContentHost.Children.Add(view);
        }

        var restart = new Button { Content = "Restartovat jako správce" };
        restart.Click += (_, _) =>
        {
            if (!Win32.RelaunchAsAdmin()) S.Log(LogKind.Error, "restart se zvýšenými oprávněními selhal");
            else Application.Current.Exit();
        };
        AdminBar.ActionButton = restart;

        CancelButton.Click += (_, _) => S.Cancel();
        LogToggle.Click += (_, _) =>
        {
            S.LogVisible = !S.LogVisible;
            UpdateShell();
        };
        LogClearButton.Click += (_, _) =>
        {
            lock (S.LogBuffer) S.LogBuffer.Clear();
            LogLines.Children.Clear();
            UpdateShell();
        };
        LogCloseButton.Click += (_, _) =>
        {
            S.LogVisible = false;
            UpdateShell();
        };

        AdminBar.ActionButton = Theme.Button("Restartovat jako správce", (_, _) =>
        {
            if (Win32.RelaunchAsAdmin()) Application.Current.Exit();
            else S.Log(LogKind.Error, "restart se zvýšenými oprávněními selhal");
        }, primary: true);

        S.ShellChanged += UpdateShell;
        S.TabRequested += SelectTab;
        S.DataChanged += OnDataChanged;

        S.Init();
        foreach (var line in S.LogBuffer) AppendLog(line);
        S.LogAdded += AppendLog;

        Nav.SelectedItem = Nav.MenuItems[0];
        SelectTab(Tab.Dashboard);
    }

    void OnDataChanged()
    {
        switch (_current)
        {
            case Tab.Dashboard: _dashboard.Rebuild(); break;
            case Tab.Relocate: _relocate.Rebuild(); break;
            case Tab.Cleaner: _cleaner.Rebuild(); break;
        }
        UpdateShell();
    }

    void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item) return;
        SelectTab(item.Tag switch
        {
            "relocate" => Tab.Relocate,
            "cleaner" => Tab.Cleaner,
            _ => Tab.Dashboard,
        });
    }

    public void SelectTab(Tab tab)
    {
        if (tab == Tab.None) return;
        _current = tab;
        _dashboard.Visibility = tab == Tab.Dashboard ? Visibility.Visible : Visibility.Collapsed;
        _relocate.Visibility = tab == Tab.Relocate ? Visibility.Visible : Visibility.Collapsed;
        _cleaner.Visibility = tab == Tab.Cleaner ? Visibility.Visible : Visibility.Collapsed;

        if (tab == Tab.Dashboard) _dashboard.Rebuild();
        if (tab == Tab.Relocate) _relocate.Rebuild();
        if (tab == Tab.Cleaner) _cleaner.Rebuild();

        if (Nav.SelectedItem is not NavigationViewItem current || (string)current.Tag != TagOf(tab))
        {
            Nav.SelectedItem = Nav.MenuItems.FirstOrDefault(i => i is NavigationViewItem item && (string)item.Tag == TagOf(tab));
        }

        UpdateShell();
    }

    static string TagOf(Tab tab) => tab switch
    {
        Tab.Relocate => "relocate",
        Tab.Cleaner => "cleaner",
        _ => "dashboard",
    };

    void AppendLog(LogLine line)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var (glyph, color) = line.Kind switch
        {
            LogKind.Good => ("\u2714", Theme.Good),
            LogKind.Warn => ("\u0021", Theme.Warn),
            LogKind.Error => ("\u2716", Theme.Error),
            _ => ("\u2022", Theme.Muted),
        };

        row.Children.Add(Theme.Txt(line.Stamp, 11, Theme.Muted, mono: true));
        var icon = Theme.Txt(glyph, 11, color);
        Grid.SetColumn(icon, 1);
        row.Children.Add(icon);
        var text = Theme.Txt(line.Text, 12, line.Kind == LogKind.Info ? Theme.TextSubtle : color, wrap: true);
        Grid.SetColumn(text, 2);
        row.Children.Add(text);

        LogLines.Children.Add(row);
        while (LogLines.Children.Count > AppState.MaxLogLines) LogLines.Children.RemoveAt(0);
        LogScroll.ChangeView(null, LogScroll.ScrollableHeight, null);
        UpdateShell();
    }

    void UpdateShell()
    {
        PageTitle.Text = _current switch
        {
            Tab.Relocate => "AppData a odkazy",
            Tab.Cleaner => "Čistič cache",
            _ => "Přehled disku",
        };
        TargetText.Text = S.Config.TargetRoot;

        AdminBar.IsOpen = !S.Elevated;
        AdminBar.Visibility = S.Elevated ? Visibility.Collapsed : Visibility.Visible;

        BusyRing.Visibility = S.Busy ? Visibility.Visible : Visibility.Collapsed;
        BusyRing.IsActive = S.Busy;
        BusyText.Visibility = S.Busy ? Visibility.Visible : Visibility.Collapsed;
        BusyText.Text = S.BusyLabel;
        CancelButton.Visibility = S.Busy ? Visibility.Visible : Visibility.Collapsed;

        StatusText.Text = S.Status;
        StatusDetail.Text = S.Progress is null
            ? ""
            : $"{S.Progress.Phase} · {S.Progress.PercentText}";
        StatusProgress.Value = S.Progress?.Fraction ?? 0;
        StatusProgress.Visibility = S.Progress is null ? Visibility.Collapsed : Visibility.Visible;

        int logCount;
        lock (S.LogBuffer) logCount = S.LogBuffer.Count;
        LogToggle.Content = $"Průběh ({logCount})";
        LogPanel.Visibility = S.LogVisible ? Visibility.Visible : Visibility.Collapsed;

        if (S.Toast is null)
        {
            ToastBar.IsOpen = false;
        }
        else
        {
            ToastBar.Message = S.Toast;
            ToastBar.Severity = InfoBarSeverity.Success;
            ToastBar.IsOpen = true;
        }
    }
}
