using LinkVault.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LinkVault.Views;

public sealed class DashboardView : UserControl
{
    readonly AppState S;
    readonly StackPanel _root = new() { Spacing = 12 };

    public DashboardView(AppState state)
    {
        S = state;
        Content = new ScrollViewer { Content = _root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Rebuild();
    }

    public void Rebuild()
    {
        _root.Children.Clear();
        _root.Children.Add(StatRow());
        _root.Children.Add(DisksCard());
        _root.Children.Add(TargetCard());
        _root.Children.Add(QuickActionsCard());
    }

    static Border StatTile(string caption, string value, Windows.UI.Color color)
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

    Grid StatRow()
    {
        var grid = new Grid { ColumnSpacing = 10 };
        var cFree = S.SystemFree();
        var cTotal = S.SystemTotal();
        var used = cTotal > 0 ? 1 - (double)cFree / cTotal : 0;
        var tiles = new[]
        {
            StatTile("Volné místo na C:", Util.HumanSize(cFree), used > 0.9 ? Theme.Error : Theme.Good),
            StatTile("Celkem C:", Util.HumanSize(cTotal), Theme.Text),
            StatTile("Přesunuto na jiné disky", Util.HumanSize(S.TotalMovedBytes()), Theme.Accent),
            StatTile("Nalezená cache", Util.HumanSize(S.CacheTargets.Aggregate(0UL, (sum, t) => sum + t.Size)), Theme.Warn),
            StatTile("Složek ke zvážení", S.Folders.Count(f => f.State is FolderState.Local).ToString(), Theme.TextSubtle),
        };
        for (int i = 0; i < tiles.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(tiles[i], i);
            grid.Children.Add(tiles[i]);
        }
        return grid;
    }

    Border DisksCard()
    {
        var card = Theme.Card();
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(Theme.Txt("Disky", 18, Theme.Text, Microsoft.UI.Text.FontWeights.SemiBold));
        stack.Children.Add(Theme.Txt("obsazení a volné místo", 12.5, Theme.Muted));

        foreach (var disk in S.Disks)
        {
            var row = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Spacing = 2 };
            left.Children.Add(Theme.Txt(disk.Name, 15, Theme.Text, Microsoft.UI.Text.FontWeights.SemiBold));
            var chips = Theme.Row(6);
            if (disk.IsSystem) chips.Children.Add(Theme.Chip("SYSTÉMOVÝ", Theme.Accent));
            if (!string.IsNullOrWhiteSpace(S.Config.TargetRoot) &&
                Util.StartsWithCi(S.Config.TargetRoot, disk.Mount)) chips.Children.Add(Theme.Chip("CÍL PŘESUNU", Theme.Good));
            if (chips.Children.Count > 0) left.Children.Add(chips);
            row.Children.Add(left);

            var bar = Theme.Bar(disk.IsSystem ? Theme.Accent : Theme.Good, 12);
            bar.Value = disk.Total > 0 ? 1 - (double)disk.Free / disk.Total : 0;
            Borderless(bar);
            Grid.SetColumn(bar, 1);
            row.Children.Add(bar);

            var free = Theme.Txt($"{Util.HumanSize(disk.Free)} volných z {Util.HumanSize(disk.Total)}", 12, Theme.TextSubtle);
            Grid.SetColumn(free, 2);
            row.Children.Add(free);

            var actions = Theme.Row(6);
            if (!disk.IsSystem)
            {
                var use = Theme.Button("Použít jako cíl přesunu", (_, _) =>
                {
                    S.Config.TargetRoot = Path.Combine(disk.Mount + "\\", "AppDataMoved");
                    S.Config.Save();
                    S.Log(LogKind.Info, $"Cílový adresář nastaven: {S.Config.TargetRoot}");
                    S.NotifyDataChanged();
                    S.NotifyShellChanged();
                });
                use.FontSize = 11.5;
                use.Padding = new Thickness(10, 3, 10, 3);
                actions.Children.Add(use);
            }
            var open = Theme.Button("Otevřít v Průzkumníku", (_, _) => Win32.OpenInExplorer(disk.Mount + "\\"));
            open.FontSize = 11.5;
            open.Padding = new Thickness(10, 3, 10, 3);
            actions.Children.Add(open);
            Grid.SetColumn(actions, 3);
            row.Children.Add(actions);

            stack.Children.Add(row);
        }

        var pct = S.SystemTotal() > 0 ? (int)((1 - (double)S.SystemFree() / S.SystemTotal()) * 100) : 0;
        stack.Children.Add(Theme.Divider());
        stack.Children.Add(Theme.Txt(
            $"C: je zaplněno z {pct} % ({Util.HumanSize(S.SystemTotal() - S.SystemFree())} z {Util.HumanSize(S.SystemTotal())})",
            12, Theme.TextSubtle));
        card.Child = stack;
        return card;
    }

    static void Borderless(ProgressBar bar)
    {
        bar.BorderThickness = new Thickness(0);
    }

    Border TargetCard()
    {
        var card = Theme.Card();
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Theme.Txt("Cílový adresář pro přesunutá data", 18, Theme.Text, Microsoft.UI.Text.FontWeights.SemiBold));
        stack.Children.Add(Theme.Txt(
            "Složky se přesouvají do podadresářů Local, Roaming a Profile. Musí ležet na jiném disku než zdroj.",
            12, Theme.Muted, wrap: true));
        var targetBox = new TextBox
        {
            Text = S.Config.TargetRoot,
            FontFamily = new FontFamily(Theme.Mono),
            FontSize = 12,
            MinWidth = 320,
        };
        var row = Theme.Row(8);
        row.Children.Add(targetBox);
        row.Children.Add(Theme.Button("Uložit", (_, _) =>
        {
            var text = targetBox.Text.Trim();
            if (text.Length == 0) return;
            S.Config.TargetRoot = text;
            S.Config.Save();
            S.Log(LogKind.Info, $"Cílový adresář změněn: {text}");
            S.NotifyDataChanged();
            S.NotifyShellChanged();
        }, primary: true));

        var suggest = Theme.Button("Doporučit největší disk", (_, _) =>
        {
            var best = S.Disks.Where(d => !d.IsSystem).Select(d => (Root: d.Mount, d.Free)).ToList();
            var pick = best.OrderByDescending(d => d.Free).FirstOrDefault();
            if (pick.Root is null)
            {
                S.Log(LogKind.Warn, "nenalezen žádný jiný pevný disk");
                return;
            }
            targetBox.Text = Path.Combine(pick.Root + "\\", "AppDataMoved");
        });
        row.Children.Add(suggest);
        var open = Theme.Button("Otevřít", (_, _) =>
        {
            if (Directory.Exists(S.Config.TargetRoot)) Win32.OpenInExplorer(S.Config.TargetRoot);
            else S.Log(LogKind.Warn, $"adresář zatím neexistuje: {S.Config.TargetRoot}");
        });
        row.Children.Add(open);
        var keepBackup = Theme.Check("Ponechat .bak zálohu po přesunu", S.Config.KeepBackup, (_, _) =>
        {
            S.Config.KeepBackup = !S.Config.KeepBackup;
            S.Config.Save();
        });
        row.Children.Add(keepBackup);
        stack.Children.Add(row);
        card.Child = stack;
        return card;
    }

    Border QuickActionsCard()
    {
        var card = Theme.Card();
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Theme.Txt("Rychlé akce", 18, Theme.Text, Microsoft.UI.Text.FontWeights.SemiBold));

        var buttons = Theme.Row(8);
        var scan = Theme.Button("Skenovat AppData", (_, _) => S.StartScan(), primary: true, glyph: "⟳");
        var cache = Theme.Button("Najít cache", (_, _) => S.StartCacheScan(), glyph: "⌕");
        var disks = Theme.Button("Aktualizovat", (_, _) =>
        {
            S.RefreshDisks();
            S.NotifyDataChanged();
            S.NotifyShellChanged();
        }, glyph: "↻");
        foreach (var button in new[] { scan, cache, disks })
        {
            button.IsEnabled = !S.Busy;
            buttons.Children.Add(button);
        }
        stack.Children.Add(buttons);
        stack.Children.Add(Theme.Txt(
            "Sken projde AppData\\Local, AppData\\Roaming a profil uživatele, změří velikosti a najde existující junction odkazy.",
            12, Theme.Muted, wrap: true));

        stack.Children.Add(Theme.Divider());
        stack.Children.Add(Theme.KvRow("Stav:", S.Status));
        stack.Children.Add(Theme.KvRow("Uložené přesuny:", $"{S.Config.Entries.Count} ({Util.HumanSize(S.TotalMovedBytes())})"));
        stack.Children.Add(Theme.KvRow("Config:", Config.Path));
        card.Child = stack;
        return card;
    }
}
