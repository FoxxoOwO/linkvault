using LinkVault.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkVault.Views;

public sealed class CleanerView : UserControl
{
    readonly AppState S;
    readonly StackPanel _root = new() { Spacing = 10 };
    bool _showErrors;

    public CleanerView(AppState state)
    {
        S = state;
        Content = new ScrollViewer { Content = _root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Rebuild();
    }

    public void Rebuild()
    {
        _root.Children.Clear();
        _root.Children.Add(Toolbar());
        _root.Children.Add(Stats());
        if (S.LastReport is not null) _root.Children.Add(ReportCard());
        _root.Children.Add(Table());
    }

    Border Toolbar()
    {
        var card = Theme.Card(padding: 12);
        var stack = new StackPanel { Spacing = 6 };
        var row = Theme.Row(8);

        var scan = Theme.Button("Najít cache", (_, _) => S.StartCacheScan(), primary: true, glyph: "⌕");
        scan.IsEnabled = !S.Busy;
        row.Children.Add(scan);

        var selectAll = Theme.Button("Vybrat vše", (_, _) =>
        {
            foreach (var target in S.CacheTargets.Where(t => !t.IsLink)) target.Selected = true;
            Rebuild();
        });
        selectAll.IsEnabled = S.CacheTargets.Count > 0;
        row.Children.Add(selectAll);

        var none = Theme.Button("Odznačit vše", (_, _) =>
        {
            foreach (var target in S.CacheTargets) target.Selected = false;
            Rebuild();
        });
        none.IsEnabled = S.CacheTargets.Count > 0;
        row.Children.Add(none);

        var logs = Theme.Check("Zahrnout i logs", S.Config.CleanLogs, (_, _) =>
        {
            S.Config.CleanLogs = !S.Config.CleanLogs;
            S.Config.Save();
            S.StartCacheScan();
        });
        row.Children.Add(logs);

        var selected = S.CacheTargets.Where(t => t.Selected).ToList();
        var clean = Theme.Button($"Vyčistit cache ({selected.Count})", (_, _) => S.StartClean(selected), danger: true);
        clean.IsEnabled = selected.Count > 0 && !S.Busy;
        row.Children.Add(clean);

        if (S.Busy)
        {
            row.Children.Add(Theme.Button("Zrušit", (_, _) => S.Cancel()));
        }

        stack.Children.Add(row);
        stack.Children.Add(Theme.Txt(
            "Smaže pouze obsah cache složek (samotné složky zůstanou). Zamčené soubory se přeskočí.",
            12, Theme.Muted, wrap: true));
        card.Child = stack;
        return card;
    }

    FrameworkElement Stats()
    {
        var grid = new Grid { ColumnSpacing = 10 };
        var total = S.CacheTargets.Aggregate(0UL, (sum, t) => sum + t.Size);
        var selected = Cleaner.TotalSelected(S.CacheTargets);
        var files = S.CacheTargets.Aggregate(0UL, (sum, t) => sum + t.Files);
        var tiles = new[]
        {
            Tile("Celkem odpadu", Util.HumanSize(total), Theme.Warn),
            Tile("Vybráno", Util.HumanSize(selected), Theme.Error),
            Tile("Cache složek", S.CacheTargets.Count.ToString(), Theme.Text),
            Tile("Souborů", files.ToString(), Theme.TextSubtle),
        };
        for (int i = 0; i < tiles.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(tiles[i], i);
            grid.Children.Add(tiles[i]);
        }
        return grid;
    }

    static Border Tile(string caption, string value, Windows.UI.Color color)
    {
        var card = Theme.Card(padding: 16);
        card.Background = Theme.Brush(Theme.Panel);
        var stack = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        var captionBlock = Theme.Txt(caption, 12, Theme.TextSubtle, Microsoft.UI.Text.FontWeights.SemiBold);
        captionBlock.HorizontalAlignment = HorizontalAlignment.Center;
        var valueBlock = Theme.Txt(value, 20, color, Microsoft.UI.Text.FontWeights.Bold);
        valueBlock.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(captionBlock);
        stack.Children.Add(valueBlock);
        card.Child = stack;
        return card;
    }

    FrameworkElement ReportCard()
    {
        var report = S.LastReport!;
        var card = Theme.Card();
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Theme.Txt("Poslední čištění", 16, Theme.Text, Microsoft.UI.Text.FontWeights.SemiBold));
        var chips = Theme.Row(6);
        chips.Children.Add(Theme.Chip($"uvolněno {Util.HumanSize(report.Freed)}", Theme.Good));
        chips.Children.Add(Theme.Chip($"{report.Deleted} souborů / {report.Dirs} složek", Theme.Accent));
        if (report.Cancelled) chips.Children.Add(Theme.Chip("zrušeno", Theme.Warn));
        chips.Children.Add(Theme.Chip($"{report.Errors} chyb", report.Errors > 0 ? Theme.Error : Theme.Muted));
        stack.Children.Add(chips);

        if (report.ErrorDetails.Count > 0)
        {
            var toggle = Theme.Button(_showErrors ? "Skrýt podrobnosti chyb" : "Podrobnosti chyb", (_, _) =>
            {
                _showErrors = !_showErrors;
                Rebuild();
            });
            toggle.FontSize = 11.5;
            toggle.Padding = new Thickness(10, 3, 10, 3);
            stack.Children.Add(toggle);
            if (_showErrors)
            {
                var errors = new ScrollViewer { MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                var lines = new StackPanel { Spacing = 2 };
                foreach (var detail in report.ErrorDetails)
                    lines.Children.Add(Theme.Txt(detail, 11, Theme.Error, mono: true, wrap: true));
                errors.Content = lines;
                stack.Children.Add(errors);
            }
        }
        card.Child = stack;
        return card;
    }

    FrameworkElement Table()
    {
        var card = Theme.Card(padding: 10);
        var stack = new StackPanel { Spacing = 6 };

        if (!S.CacheScanDone)
        {
            stack.Children.Add(EmptyState("Zatím nebyly nalezeny žádné cache složky",
                "Spusťte \"Najít cache\" pro prohledání AppData."));
        }
        else if (S.CacheTargets.Count == 0)
        {
            stack.Children.Add(EmptyState("Žádná cache nenalezena", "Zkuste povolit logs nebo jinou aplikaci."));
        }
        else
        {
            foreach (var target in S.CacheTargets.Take(400)) stack.Children.Add(CacheRow(target));
        }

        card.Child = stack;
        return card;
    }

    FrameworkElement EmptyState(string title, string hint)
    {
        var card = new Border
        {
            Background = Theme.Brush(Theme.CardBg),
            BorderBrush = Theme.Brush(Theme.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(24),
            Margin = new Thickness(0, 10, 0, 10),
        };
        var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        var t = Theme.Txt(title, 15, Theme.Text, Microsoft.UI.Text.FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        var h = Theme.Txt(hint, 12, Theme.Muted);
        h.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(t);
        stack.Children.Add(h);
        card.Child = stack;
        return card;
    }

    Border CacheRow(CacheTarget target)
    {
        var row = new Border
        {
            Background = Theme.Brush(Theme.CardBg),
            BorderBrush = Theme.Brush(Theme.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 7, 10, 7),
        };
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = new CheckBox { IsChecked = target.Selected, IsEnabled = !target.IsLink, MinWidth = 0, Padding = new Thickness(0) };
        check.Click += (_, _) =>
        {
            target.Selected = check.IsChecked == true;
            Rebuild();
        };
        grid.Children.Add(check);

        var mid = new StackPanel { Spacing = 2 };
        var head = Theme.Row(6);
        var appChip = Theme.Chip(target.App, Theme.Accent);
        appChip.MaxWidth = 230;
        head.Children.Add(appChip);
        head.Children.Add(Theme.Txt(target.Kind.Label(), 13.5, Theme.Text, Microsoft.UI.Text.FontWeights.Bold));
        head.Children.Add(Theme.Chip($"{Util.ShortSize(target.Size)} / {target.Files} souborů",
            target.Size > 100UL * 1024 * 1024 ? Theme.Warn : Theme.Muted));
        if (target.IsLink) head.Children.Add(Theme.Chip("junction", Theme.TextSubtle));
        mid.Children.Add(head);
        mid.Children.Add(Theme.Txt(Util.EllipsizeMiddle(target.Path, 100), 11, Theme.Muted, mono: true));
        Grid.SetColumn(mid, 2);
        grid.Children.Add(mid);

        var open = Theme.Button("Otevřít", (_, _) => Win32.OpenInExplorer(target.Path));
        open.FontSize = 11.5;
        open.Padding = new Thickness(10, 3, 10, 3);
        Grid.SetColumn(open, 3);
        grid.Children.Add(open);

        row.Child = grid;
        return row;
    }
}
