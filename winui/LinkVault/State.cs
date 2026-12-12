using LinkVault.Core;
using Microsoft.UI.Dispatching;

namespace LinkVault;

public enum LogKind { Info, Good, Warn, Error }

public sealed record LogLine(LogKind Kind, string Text, string Stamp);

public sealed class ProgressInfo
{
    public string Phase = "";
    public string Detail = "";
    public ulong Done;
    public ulong Total;
    public double Fraction => Total == 0 ? 0 : Math.Min(1.0, (double)Done / Total);
    public string PercentText => Total == 0 ? "" : $"{Fraction * 100:0} %";
}

public sealed record DiskInfo(string Name, string Mount, ulong Total, ulong Free, bool IsSystem);

public enum SortMode { SizeDesc, NameAsc, StatusFirst }

public sealed class AppState
{
    public const string AppName = "LinkVault";
    public const string AppVersion = "0.1.0";
    public const int MaxLogLines = 500;
    const int WatchdogSeconds = 900;

    public static AppState Instance { get; } = new();

    public Config Config = new();
    public List<FolderEntry> Folders = [];
    public List<CacheTarget> CacheTargets = [];
    public CleanReport? LastReport;
    public List<DiskInfo> Disks = [];
    public bool ScanDone;
    public bool CacheScanDone;
    public string Status = "Připraven";
    public bool Busy;
    public string BusyLabel = "";
    public ProgressInfo? Progress;
    public string? Toast;
    public DateTime ToastAt;
    public bool Elevated;
    public bool LogVisible;
    public readonly List<LogLine> LogBuffer = [];

    public event Action? DataChanged;
    public event Action? ShellChanged;
    public event Action<LogLine>? LogAdded;

    CancellationTokenSource? _cts;
    DateTime _busySince;

    DispatcherQueue? Dispatcher => App.Main?.DispatcherQueue;

    public void OnUi(Action action)
    {
        var queue = Dispatcher;
        if (queue is null || queue.HasThreadAccess) action();
        else queue.TryEnqueue(() => action());
    }

    public void Init()
    {
        Elevated = Win32.IsElevated();
        var (config, warning) = Core.Config.Load();
        Config = config;
        if (warning is not null) Log(LogKind.Warn, warning);
        Log(LogKind.Info, $"{AppName} {AppVersion} spuštěn ({(Elevated ? "zvýšená oprávnění" : "bez admin práv")})");
        Log(LogKind.Info, $"Cílový adresář: {Config.TargetRoot} | zaznamenaných přesunů: {Config.Entries.Count}");
        RefreshDisks();
        VerifyConfigEntries();
    }

    void VerifyConfigEntries()
    {
        var broken = new List<string>();
        var healthy = 0;
        foreach (var entry in Config.Entries)
        {
            var target = Win32.ReparseTarget(entry.source);
            if (target is not null && Util.PathsEq(target, entry.target)) healthy++;
            else broken.Add(entry.name);
        }
        if (healthy > 0) Log(LogKind.Good, $"{healthy} junction odkazů je aktivních");
        if (broken.Count > 0) Log(LogKind.Warn, $"{broken.Count} záznamů v config.toml nemá platný odkaz: {string.Join(", ", broken)}");
    }

    public void RefreshDisks()
    {
        var list = new List<DiskInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                var mount = drive.Name.TrimEnd('\\').ToUpperInvariant();
                var (free, total) = Win32.FreeSpace(mount);
                list.Add(new DiskInfo($"{drive.VolumeLabel} ({mount})".TrimStart(), mount, total, free,
                    mount.StartsWith("C:", StringComparison.OrdinalIgnoreCase)));
            }
            catch
            {
                // skip unreadable drives
            }
        }
        list.Sort((a, b) =>
        {
            if (a.IsSystem != b.IsSystem) return a.IsSystem ? -1 : 1;
            return string.Compare(a.Mount, b.Mount, StringComparison.OrdinalIgnoreCase);
        });
        Disks = list;
    }

    public ulong TotalMovedBytes() => Config.TotalMovedBytes();

    public ulong SystemFree() => Disks.FirstOrDefault(d => d.IsSystem)?.Free ?? 0;
    public ulong SystemTotal() => Disks.FirstOrDefault(d => d.IsSystem)?.Total ?? 0;

    public void Log(LogKind kind, string text)
    {
        var line = new LogLine(kind, text, Win32.LocalClock());
        lock (LogBuffer)
        {
            LogBuffer.Add(line);
            if (LogBuffer.Count > MaxLogLines) LogBuffer.RemoveRange(0, LogBuffer.Count - MaxLogLines);
        }
        OnUi(() => LogAdded?.Invoke(line));
    }

    public void SetStatus(string status)
    {
        OnUi(() =>
        {
            Status = status;
            ShellChanged?.Invoke();
        });
    }

    public void ShowToast(string text)
    {
        OnUi(() =>
        {
            Toast = text;
            ToastAt = DateTime.Now;
            ShellChanged?.Invoke();
        });
        _ = ClearToastAsync(text);
    }

    async Task ClearToastAsync(string text)
    {
        await Task.Delay(6000);
        OnUi(() =>
        {
            if (Toast == text) Toast = null;
            ShellChanged?.Invoke();
        });
    }

    public void NotifyDataChanged() => OnUi(() => DataChanged?.Invoke());
    public void NotifyShellChanged() => OnUi(() => ShellChanged?.Invoke());

    void BeginBusy(string label)
    {
        _cts = new CancellationTokenSource();
        Busy = true;
        BusyLabel = label;
        _busySince = DateTime.UtcNow;
        Progress = null;
    }

    void EndBusy()
    {
        Busy = false;
        Progress = null;
        _cts?.Dispose();
        _cts = null;
        NotifyShellChanged();
        NotifyDataChanged();
        RefreshDisks();
    }

    public void Cancel()
    {
        if (!Busy || _cts is null) return;
        _cts.Cancel();
        Log(LogKind.Warn, $"{BusyLabel}: požadavek na zrušení…");
        SetStatus("Ruším…");
    }

    public bool StartScan()
    {
        if (Busy) return false;
        BeginBusy("Skenování");
        SetStatus("Skenuji AppData…");
        Log(LogKind.Info, @"Spuštěno skenování AppData\Local a Roaming");
        var token = _cts!.Token;
        EmitProgress("Skenování", "Spouštím…", 0, 0);

        Run(async () =>
        {
            var folders = await Task.Run(() => Scanner.Scan(Config.Entries, Config, p =>
            {
                EmitProgress("Skenování", $"{p.Current} ({p.FoldersDone}/{p.FoldersTotal})", (ulong)p.FoldersDone, (ulong)p.FoldersTotal);
            }, token, out _), token);

            Folders = folders;
            ScanDone = true;
            var onC = folders.Count(f => f.State is FolderState.Local);
            var moved = folders.Count(f => f.State is FolderState.Junction);
            Log(LogKind.Good, $"Sken hotov: {folders.Count} složek, {onC} na C:, {moved} už přesunutých");
            SetStatus($"Sken hotov: {folders.Count} složek, {onC} na C:, {moved} už přesunutých");
            NotifyDataChanged();
            RequestTab(Tab.Relocate);
        });
        return true;
    }

    public bool StartCacheScan()
    {
        if (Busy) return false;
        BeginBusy("Hledání cache");
        SetStatus("Hledám cache složky…");
        Log(LogKind.Info, "Spuštěno hledání Electron cache v AppData");
        var includeLogs = Config.CleanLogs;
        var token = _cts!.Token;
        EmitProgress("Hledání cache", "Procházím AppData…", 0, 0);

        Run(async () =>
        {
            var targets = await Task.Run(() => Cleaner.Scan(includeLogs, token, (done, name) =>
                EmitProgress("Hledání cache", $"Procházím {name}…", (ulong)done, 2)), token);

            CacheTargets = targets;
            CacheScanDone = true;
            var total = Cleaner.TotalSelected(targets);
            Log(LogKind.Good, $"Nalezeno {targets.Count} cache v {targets.Select(t => t.App).Distinct().Count()} složkách ({Util.HumanSize(total)})");
            SetStatus($"Nalezeno {targets.Count} cache");
            NotifyDataChanged();
            RequestTab(Tab.Cleaner);
        });
        return true;
    }

    public bool StartClean(IReadOnlyList<CacheTarget> selected)
    {
        if (Busy) return false;
        BeginBusy("Čištění");
        SetStatus("Čistím cache…");
        Log(LogKind.Info, $"Čištění {selected.Count} cache složek zahájeno");
        var token = _cts!.Token;
        EmitProgress("Čištění", "Spouštím…", 0, 0);

        Run(async () =>
        {
            var report = await Task.Run(() => Cleaner.Clean(selected.ToList(), token,
                (freed, index, label) => EmitProgress("Čištění", $"{index}/{selected.Count} {label}", freed, 0)), token);

            LastReport = report;
            var note = report.Cancelled ? ", zrušeno" : "";
            Log(report.Success ? LogKind.Good : LogKind.Warn,
                $"Čištění hotovo: uvolněno {Util.HumanSize(report.Freed)} ({report.Deleted} souborů{note}, {report.Errors} chyb)");
            foreach (var detail in report.ErrorDetails) Log(LogKind.Error, detail);
            SetStatus($"Čištění hotovo: uvolněno {Util.HumanSize(report.Freed)}");
            ShowToast(report.Success ? "Cache vyčištěna" : "Čištění dokončeno s chybami");
            NotifyDataChanged();
            if (CacheScanDone) StartCacheScan();
        });
        return true;
    }

    public bool StartMove(string source, bool keepBackup)
    {
        if (Busy) return false;
        BeginBusy("Přesun");
        var token = _cts!.Token;

        Run(async () =>
        {
            var result = await Task.Run(() => Relocator.MoveFolder(Config, source, keepBackup,
                phase => EmitProgress(phase.Label(), "", 0, 0),
                (level, message) => Log(Convert(level), message),
                (done, total) => EmitProgress("Kopírování", "", done, total),
                token), token);

            foreach (var warning in result.Warnings) Log(LogKind.Warn, warning);
            if (result.Entry is not null)
            {
                Config.AddEntry(result.Entry);
                Config.Save();
                Log(LogKind.Good, $"{result.Entry.name} přesunuto do {result.Entry.target}");
                SetStatus($"{result.Entry.name} přesunuto do {result.Entry.target}");
                ShowToast("Přesun dokončen");
            }
            else
            {
                Log(LogKind.Error, result.Error ?? "přesun selhal");
                SetStatus($"Přesun selhal: {result.Error}");
                ShowToast("Přesun selhal");
            }
            NotifyDataChanged();
            if (ScanDone) StartScan();
        });
        return true;
    }

    public bool StartRestore(MovedEntry entry, bool deleteTarget)
    {
        if (Busy) return false;
        BeginBusy("Navracení");
        var token = _cts!.Token;

        Run(async () =>
        {
            var (ok, error) = await Task.Run(() => Relocator.Restore(Config, entry, deleteTarget,
                phase => EmitProgress(phase.Label(), "", 0, 0),
                (level, message) => Log(Convert(level), message),
                (done, total) => EmitProgress("Kopírování zpět", "", done, total),
                token), token);

            if (ok)
            {
                Config.Save();
                SetStatus($"{entry.name} vráceno na disk C:");
                ShowToast("Složka vrácena na C:");
            }
            else
            {
                SetStatus($"Navracení selhalo: {error}");
                ShowToast("Navracení selhalo");
            }
            NotifyDataChanged();
            if (ScanDone) StartScan();
        });
        return true;
    }

    static LogKind Convert(Level level) => level switch
    {
        Level.Good => LogKind.Good,
        Level.Warn => LogKind.Warn,
        Level.Error => LogKind.Error,
        _ => LogKind.Info,
    };

    public void EmitProgress(string phase, string detail, ulong done, ulong total)
    {
        OnUi(() =>
        {
            Progress = new ProgressInfo { Phase = phase, Detail = detail, Done = done, Total = total };
            ShellChanged?.Invoke();
        });
    }

    async void Run(Func<Task> work)
    {
        try
        {
            var watchdog = Task.Delay(TimeSpan.FromSeconds(WatchdogSeconds));
            var task = work();
            var finished = await Task.WhenAny(task, watchdog);
            if (finished == watchdog)
            {
                Log(LogKind.Warn, $"{BusyLabel}: pracovní vlákno přestalo odpovídat");
                SetStatus("Úloha přestala odpovídat");
            }
            else
            {
                await task;
            }
        }
        catch (OperationCanceledException)
        {
            Log(LogKind.Warn, $"{BusyLabel}: zrušeno");
            SetStatus("Zrušeno");
        }
        catch (Exception ex)
        {
            Log(LogKind.Error, $"{BusyLabel}: {ex.Message}");
            SetStatus($"Chyba: {ex.Message}");
        }
        finally
        {
            EndBusy();
        }
    }

    public Tab RequestedTab { get; private set; } = Tab.None;
    public event Action<Tab>? TabRequested;

    public void RequestTab(Tab tab)
    {
        RequestedTab = tab;
        OnUi(() => TabRequested?.Invoke(tab));
    }
}

public enum Tab { None, Dashboard, Relocate, Cleaner }
