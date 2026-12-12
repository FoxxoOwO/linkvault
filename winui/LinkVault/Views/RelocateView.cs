using LinkVault.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LinkVault.Views;

public sealed class RelocateView : UserControl
{
    readonly AppState S;
    readonly StackPanel _root = new() { Spacing = 10 };
    string _searchText = "";
    double _minSizeMb;
    SortMode _sortMode = SortMode.SizeDesc;
    bool _scopeLocal = true, _scopeRoaming = true, _scopeProfile = true, _onlyMoved;

    public RelocateView(AppState state)
    {
        S = state;
        Content = new ScrollViewer { Content = _root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Rebuild();
    }

    public void Rebuild()
    {
        _root.Children.Clear();
        _root.Children.Add(Toolbar());
        _root.Children.Add(SummaryChips());
        _root.Children.Add(Table());
        if (S.Config.Entries.Count > 0) _root.Children.Add(History());
    }

    CheckBox ScopeCheck(string label, bool value, Action<bool> set) =>
        Theme.Check(label, value, (_, _) =>
        {
            set(!value);
            Rebuild();
        });

    Border Toolbar()
    {
        var card = Theme.Card(padding: 12);
        var stack = new StackPanel { Spacing = 8 };

        var row1 = Theme.Row(8);
        var scan = Theme.Button("Nový sken", (_, _) => S.StartScan(), primary: true, glyph: "⟳");
        scan.IsEnabled = !S.Busy;
        row1.Children.Add(scan);
        row1.Children.Add(Theme.Txt("Hledat:", 12, Theme.Muted));
        var search = new TextBox
        {
            Text = _searchText,
            Width = 200,
            PlaceholderText = "název složky",
            FontSize = 12,
        };
        search.TextChanged += (_, _) =>
        {
            _searchText = search.Text;
            Rebuild();
        };
        row1.Children.Add(search);
        row1.Children.Add(Theme.Txt("Min. velikost:", 12, Theme.Muted));
        var minSize = new Slider { Minimum = 0, Maximum = 5000, Value = _minSizeMb, Width = 160, StepFrequency = 10 };
        minSize.ValueChanged += (_, e) =>
        {
            _minSizeMb = e.NewValue;
            Rebuild();
        };
        row1.Children.Add(minSize);
        row1.Children.Add(Theme.Txt($"{_minSizeMb:0} MB", 12, Theme.TextSubtle, mono: true));
        var sort = new ComboBox { Width = 170, FontSize = 12 };
        sort.Items.Add("Největší první");
        sort.Items.Add("Podle názvu");
        sort.Items.Add("Přesunuté první");
        sort.SelectedIndex = (int)_sortMode;
        sort.SelectionChanged += (_, _) =>
        {
            _sortMode = (SortMode)Math.Max(0, sort.SelectedIndex);
            Rebuild();
        };
        row1.Children.Add(sort);
        stack.Children.Add(row1);

        var row2 = Theme.Row(6);
        row2.Children.Add(ScopeCheck(@"AppData\Local", _scopeLocal, v => _scopeLocal = v));
        row2.Children.Add(ScopeCheck(@"AppData\Roaming", _scopeRoaming, v => _scopeRoaming = v));
        row2.Children.Add(ScopeCheck("Profil uživatele", _scopeProfile, v => _scopeProfile = v));
        row2.Children.Add(ScopeCheck(@"Jen přesunuté", _onlyMoved, v => _onlyMoved = v));
        var openLocal = Theme.Button(@"Otevřít AppData", (_, _) =>
            Win32.OpenInExplorer(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
        openLocal.FontSize = 11.5;
        openLocal.Padding = new Thickness(10, 3, 10, 3);
        var openProfile = Theme.Button("Otevřít profil", (_, _) => Win32.OpenInExplorer(Scanner.UserProfileRoot()));
        openProfile.FontSize = 11.5;
        openProfile.Padding = new Thickness(10, 3, 10, 3);
        row2.Children.Add(openLocal);
        row2.Children.Add(openProfile);
        stack.Children.Add(row2);

        card.Child = stack;
        return card;
    }

    FrameworkElement SummaryChips()
    {
        var row = Theme.Row(8);
        var onC = S.Folders.Count(f => f.State is FolderState.Local);
        var moved = S.Folders.Count(f => f.State is FolderState.Junction);
        row.Children.Add(Theme.Chip($"{S.Folders.Count} složek", Theme.TextSubtle));
        row.Children.Add(Theme.Chip($"na C: {onC}", Theme.Warn));
        row.Children.Add(Theme.Chip($"přesunuto: {moved}", Theme.Good));

        var filtered = Filtered().ToList();
        if (filtered.Count != S.Folders.Count)
            row.Children.Add(Theme.Chip($"zobrazeno {filtered.Count} z {S.Folders.Count}", Theme.Accent));
        return row;
    }

    IEnumerable<FolderEntry> Filtered()
    {
        var query = _searchText.Trim();
        var minBytes = (ulong)(_minSizeMb * 1024 * 1024);
        foreach (var folder in S.Folders)
        {
            if (folder.Scope == Scope.Local && !_scopeLocal) continue;
            if (folder.Scope == Scope.Roaming && !_scopeRoaming) continue;
            if (folder.Scope == Scope.Profile && !_scopeProfile) continue;
            if (_onlyMoved && folder.State is not FolderState.Junction) continue;
            if (query.Length > 0 && !folder.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (folder.Size < minBytes) continue;
            yield return folder;
        }
    }

    IEnumerable<FolderEntry> Sorted()
    {
        var rows = Filtered();
        return _sortMode switch
        {
            SortMode.NameAsc => rows.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase),
            SortMode.StatusFirst => rows.OrderByDescending(f => f.State is FolderState.Junction).ThenByDescending(f => f.Size),
            _ => rows.OrderByDescending(f => f.Size),
        };
    }

    FrameworkElement Table()
    {
        var card = Theme.Card(padding: 10);
        var stack = new StackPanel { Spacing = 6 };

        var header = new Grid { Margin = new Thickness(8, 2, 8, 2), ColumnSpacing = 10 };
        AddColumns(header);
        header.Children.Add(Theme.Txt("SLOŽKA", 10.5, Theme.Muted));
        var sizeHead = Theme.Txt("VELIKOST", 10.5, Theme.Muted);
        sizeHead.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(sizeHead, 1);
        header.Children.Add(sizeHead);
        var stateHead = Theme.Txt("STAV", 10.5, Theme.Muted);
        Grid.SetColumn(stateHead, 2);
        header.Children.Add(stateHead);
        var actionHead = Theme.Txt("AKCE", 10.5, Theme.Muted);
        actionHead.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(actionHead, 3);
        header.Children.Add(actionHead);
        stack.Children.Add(header);

        var rows = Sorted().ToList();
        if (!S.ScanDone)
        {
            stack.Children.Add(EmptyState("Zatím nebylo skenováno", "Spusťte \"Nový sken\" pro analýzu AppData složek."));
        }
        else if (rows.Count == 0)
        {
            stack.Children.Add(EmptyState("Žádná složka neodpovídá filtru", "Zkuste zrušit filtr nebo zmenšit minimální velikost."));
        }
        else
        {
            var list = new StackPanel { Spacing = 4 };
            foreach (var folder in rows.Take(400)) list.Children.Add(FolderRow(folder));
            stack.Children.Add(list);
        }

        card.Child = stack;
        return card;
    }

    static void AddColumns(Grid grid)
    {
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(215) });
    }

    static FrameworkElement EmptyState(string title, string hint)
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

    Border FolderRow(FolderEntry folder)
    {
        var row = new Border
        {
            Background = Theme.Brush(Theme.CardBg),
            BorderBrush = Theme.Brush(Theme.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
        };
        var grid = new Grid { ColumnSpacing = 10 };
        AddColumns(grid);

        var left = new StackPanel { Spacing = 2 };
        var head = Theme.Row(6);
        head.Children.Add(Theme.Chip(folder.Scope.Badge(),
            folder.Scope == Scope.Local ? Theme.Accent : folder.Scope == Scope.Roaming ? Theme.Purple : Theme.Good));
        head.Children.Add(Theme.Txt(folder.Name, 14, Theme.Text, Microsoft.UI.Text.FontWeights.Bold));
        if (folder.Managed && folder.State is FolderState.Local)
            head.Children.Add(Theme.Chip("záznam bez odkazu", Theme.Warn));
        left.Children.Add(head);

        var pathText = folder.State is FolderState.Junction junction
            ? $"{folder.Path} → {junction.Target}"
            : folder.Path;
        left.Children.Add(Theme.Txt(Util.EllipsizeMiddle(pathText, 96), 11, Theme.Muted, mono: true));
        grid.Children.Add(left);

        var size = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Right };
        size.Children.Add(Theme.Txt(Util.ShortSize(folder.Size), 13.5, Theme.Text, mono: true));
        var files = Theme.Txt(folder.Files > 0 ? $"{folder.Files} souborů" : "", 11, Theme.Muted);
        files.HorizontalAlignment = HorizontalAlignment.Right;
        size.Children.Add(files);
        Grid.SetColumn(size, 1);
        grid.Children.Add(size);

        var state = new StackPanel { Spacing = 2 };
        var (text, color) = folder.State switch
        {
            FolderState.Junction { Healthy: true } healthyJunction =>
                ($"Přesunuto ({Util.DriveOf(healthyJunction.Target)})", Theme.Good),
            FolderState.Junction => ("Odkaz nefunkční", Theme.Error),
            FolderState.Broken broken => ($"Poškozeno: {broken.Reason}", Theme.Error),
            FolderState.Missing => ("Složka nenalezena", Theme.Muted),
            FolderState.Blocked blocked => ($"Vyloučeno: {blocked.Reason}", Theme.Muted),
            _ => ("Na disku C:", Theme.Warn),
        };
        state.Children.Add(Theme.Chip(text, color));
        if (folder.State is FolderState.Junction j)
            state.Children.Add(Theme.Txt(Util.EllipsizeMiddle(j.Target, 34), 10.5, Theme.Muted, mono: true));
        Grid.SetColumn(state, 2);
        grid.Children.Add(state);

        var actions = Theme.Row(6);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var open = Theme.Button("Otevřít", (_, _) => Win32.OpenInExplorer(folder.Path));
        open.FontSize = 11.5;
        open.Padding = new Thickness(10, 3, 10, 3);
        actions.Children.Add(open);

        if (folder.State is FolderState.Junction && folder.CanRestore)
        {
            var back = Theme.Button("Vrátit…", (_, _) => ConfirmRestore(folder.Managed ? S.Config.EntryFor(folder.Path) : null));
            back.FontSize = 11.5;
            back.Padding = new Thickness(10, 3, 10, 3);
            actions.Children.Add(back);
        }
        else if (folder.CanMove)
        {
            var move = Theme.Button("Přesunout…", (_, _) => ConfirmMove(folder), primary: true);
            move.FontSize = 11.5;
            move.Padding = new Thickness(10, 3, 10, 3);
            move.IsEnabled = !S.Busy;
            actions.Children.Add(move);
        }
        else
        {
            actions.Children.Add(Theme.Txt("—", 12, Theme.Muted));
        }
        Grid.SetColumn(actions, 3);
        grid.Children.Add(actions);

        row.Child = grid;
        return row;
    }

    FrameworkElement History()
    {
        var card = Theme.Card();
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Theme.Txt("Historie přesunů", 18, Theme.Text, Microsoft.UI.Text.FontWeights.SemiBold));
        stack.Children.Add(Theme.Txt("(uloženo v config.toml)", 11.5, Theme.Muted));

        var scroll = new ScrollViewer { MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var list = new StackPanel { Spacing = 6 };
        foreach (var entry in S.Config.Entries)
        {
            var rowBorder = Theme.Card(radius: 10, padding: 10);
            var rowStack = new StackPanel { Spacing = 4 };
            var head = Theme.Row(6);
            head.Children.Add(Theme.Txt(entry.name, 13, Theme.Text, Microsoft.UI.Text.FontWeights.Bold));
            head.Children.Add(Theme.Chip(Scopes.Parse(entry.scope, true).Badge(), Theme.Accent));
            head.Children.Add(Theme.Chip(Util.HumanSize(entry.bytes), Theme.Accent));
            head.Children.Add(Theme.Chip(Util.HumanAge(entry.moved_at), Theme.Muted));
            var linkTarget = Win32.ReparseTarget(entry.source);
            bool healthy = linkTarget is not null && Util.PathsEq(linkTarget, entry.target);
            head.Children.Add(Theme.Chip(healthy ? "odkaz aktivní" : "odkaz chybí", healthy ? Theme.Good : Theme.Error));

            var back = Theme.Button("Vrátit…", (_, _) => ConfirmRestore(entry));
            back.FontSize = 11.5;
            back.Padding = new Thickness(10, 3, 10, 3);
            head.Children.Add(back);
            var openTarget = Theme.Button("Cíl", (_, _) =>
            {
                var path = Directory.Exists(entry.target) ? entry.target : entry.source;
                Win32.OpenInExplorer(path);
            });
            openTarget.FontSize = 11.5;
            openTarget.Padding = new Thickness(10, 3, 10, 3);
            head.Children.Add(openTarget);

            rowStack.Children.Add(head);
            rowStack.Children.Add(Theme.Txt(Util.EllipsizeMiddle($"{entry.source}  →  {entry.target}", 130), 10.5, Theme.Muted, mono: true));
            rowBorder.Child = rowStack;
            list.Children.Add(rowBorder);
        }
        scroll.Content = list;
        stack.Children.Add(scroll);
        card.Child = stack;
        return card;
    }

    async void ConfirmMove(FolderEntry folder)
    {
        var target = Relocator.PreviewTarget(S.Config, folder.Scope, folder.Name);
        var free = Win32.AvailableSpace(S.Config.TargetRoot);
        bool sameVolume = Util.SameVolume(folder.Path, S.Config.TargetRoot);
        bool targetExists = Directory.Exists(target);
        bool enoughSpace = free >= folder.Size + Relocator.FreeSpaceMargin;
        bool canProceed = !sameVolume && !targetExists && enoughSpace;

        var dialog = new ContentDialog
        {
            Title = "Přesunout složku na jiný disk?",
            PrimaryButtonText = "Přesunout",
            CloseButtonText = "Zrušit",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        var content = new StackPanel { Spacing = 8, Width = 560 };
        content.Children.Add(Theme.KvRow("Zdroj:", folder.Path));
        content.Children.Add(Theme.KvRow("Cíl:", target));
        content.Children.Add(Theme.KvRow("Velikost:", $"{Util.HumanSize(folder.Size)} ({folder.Files} souborů)"));
        content.Children.Add(Theme.KvRow("Volné místo na cíli:", $"{Util.HumanSize(free)} z {Util.HumanSize(Win32.FreeSpace(S.Config.TargetRoot).total)}"));
        content.Children.Add(Theme.Divider());

        if (sameVolume) content.Children.Add(DialogLine("Zdroj i cíl jsou na stejném disku — přesun nic neuvolní.", Theme.Error));
        if (targetExists) content.Children.Add(DialogLine($"Cílový adresář už existuje: {target}", Theme.Error));
        if (!enoughSpace) content.Children.Add(DialogLine("Na cílovém disku chybí místo (potřeba včetně rezervy 256 MiB).", Theme.Error));
        if (canProceed) content.Children.Add(DialogLine("Kontroly prošly: jiný svazek, cíl je volný, dostatek místa.", Theme.Good));
        if (!S.Elevated) content.Children.Add(DialogLine("Běžíte bez admin práv — vytvoření odkazu může selhat.", Theme.Warn));

        var keepBackup = Theme.Check("Ponechat .bak zálohu i po úspěšném přesunu", S.Config.KeepBackup, (_, _) => { });
        content.Children.Add(keepBackup);
        content.Children.Add(Theme.Txt(
            "Data se zkopírují, zkontrolují, originál se přejmenuje na .bak, vytvoří se junction a teprve poté se záloha smaže. Při jakékoli chybě se vše vrátí zpět.",
            11.5, Theme.Muted, wrap: true));
        dialog.Content = content;
        dialog.IsPrimaryButtonEnabled = canProceed;

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        S.StartMove(folder.Path, keepBackup.IsChecked == true);
    }

    static TextBlock DialogLine(string text, Windows.UI.Color color) => Theme.Txt(text, 12, color, wrap: true);

    async void ConfirmRestore(MovedEntry? entry)
    {
        if (entry is null)
        {
            S.Log(LogKind.Warn, "k této složce není záznam v config.toml - nelze vrátit");
            return;
        }

        var free = Win32.AvailableSpace(Scanner.UserProfileRoot());
        var linkTarget = Win32.ReparseTarget(entry.source);
        bool linkMatches = linkTarget is not null && Util.PathsEq(linkTarget, entry.target);
        bool enoughSpace = free >= entry.bytes + Relocator.FreeSpaceMargin;

        var dialog = new ContentDialog
        {
            Title = "Vrátit složku zpět na disk C?",
            PrimaryButtonText = "Vrátit na C:",
            CloseButtonText = "Zrušit",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        var content = new StackPanel { Spacing = 8, Width = 520 };
        content.Children.Add(Theme.KvRow("Název:", entry.name));
        content.Children.Add(Theme.KvRow("Data na:", entry.target));
        content.Children.Add(Theme.KvRow("Obnovit do:", entry.source));
        content.Children.Add(Theme.KvRow("Velikost:", Util.HumanSize(entry.bytes)));
        content.Children.Add(Theme.KvRow("Volné místo na C:", Util.HumanSize(free)));
        content.Children.Add(Theme.Divider());
        if (!linkMatches) content.Children.Add(DialogLine("Odkaz neodpovídá záznamu v config.toml.", Theme.Warn));
        if (!enoughSpace) content.Children.Add(DialogLine("Na systémovém disku není dost místa.", Theme.Error));
        if (linkMatches && enoughSpace)
            content.Children.Add(DialogLine("Data se zkopírují na C:, odkaz se odstraní a složka se obnoví.", Theme.Good));

        var deleteTarget = Theme.Check("Smazat i zkopírovaná data na cílovém disku", true, (_, _) => { });
        content.Children.Add(deleteTarget);
        content.Children.Add(Theme.Txt(
            "Bez smazání zůstanou data na cílovém disku jako záloha — uvolní se jen po ručním smazání.",
            11.5, Theme.Muted, wrap: true));
        dialog.Content = content;
        dialog.IsPrimaryButtonEnabled = linkMatches && enoughSpace;

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        S.StartRestore(entry, deleteTarget.IsChecked == true);
    }
}
