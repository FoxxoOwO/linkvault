namespace LinkVault.Core;

public enum Scope { Local, Roaming, Profile }

public static class Scopes
{
    public static string DirName(this Scope scope) => scope switch
    {
        Scope.Local => "Local",
        Scope.Roaming => "Roaming",
        _ => "Profile",
    };

    public static string Label(this Scope scope) => scope switch
    {
        Scope.Local => @"AppData\Local",
        Scope.Roaming => @"AppData\Roaming",
        _ => "Profil uživatele",
    };

    public static string Badge(this Scope scope) => scope switch
    {
        Scope.Local => "Local",
        Scope.Roaming => "Roaming",
        _ => "Profil",
    };

    public static Scope Parse(string? text, bool lenient = false)
    {
        var t = (text ?? "").Trim().ToLowerInvariant();
        return t switch
        {
            "local" => Scope.Local,
            "roaming" => Scope.Roaming,
            "profile" => Scope.Profile,
            _ => lenient ? Scope.Local : throw new ArgumentException($"neznámý scope: {text}"),
        };
    }
}

public abstract record FolderState
{
    public sealed record Local : FolderState;
    public sealed record Junction(string Target, bool Healthy) : FolderState;
    public sealed record Broken(string Reason) : FolderState;
    public sealed record Missing : FolderState;
    public sealed record Blocked(string Reason) : FolderState;

    public bool CanMove => this is Local or Broken;
}

public sealed class FolderEntry
{
    public required string Name { get; init; }
    public required Scope Scope { get; init; }
    public required string Path { get; init; }
    public ulong Size { get; set; }
    public ulong Files { get; set; }
    public required FolderState State { get; set; }
    public bool Managed { get; set; }

    public bool CanMove => State.CanMove;
    public bool CanRestore => Managed && State is FolderState.Junction;
}

public readonly record struct ScanProgress(int FoldersTotal, int FoldersDone, ulong Bytes, string Current);

public static class Scanner
{
    static readonly Dictionary<string, string> ProfileBlocked = new(StringComparer.OrdinalIgnoreCase)
    {
        ["appdata"] = "systémová složka AppData",
        ["desktop"] = "složka plochy",
        ["documents"] = "složka dokumentů",
        ["downloads"] = "složka stažených souborů",
        ["pictures"] = "složka obrázků",
        ["music"] = "složka hudby",
        ["videos"] = "složka videí",
        ["contacts"] = "kontakty",
        ["links"] = "odkazy",
        ["favorites"] = "oblíbené položky",
        ["saved games"] = "uložené hry",
        ["searches"] = "uložená hledání",
        ["application data"] = "junction pro AppData\\Roaming",
        ["local settings"] = "junction pro AppData\\Local",
        ["cookies"] = "cookies prohlížeče",
        ["nethood"] = "síťové okolí",
        ["printer shortcuts"] = "tiskárny",
        ["recent"] = "poslední dokumenty",
        ["sendto"] = "nabídka Odeslat",
        ["start menu"] = "nabídka Start",
        ["templates"] = "šablony",
        ["desktop.ini"] = "systémový soubor",
        [".ssh"] = "privátní SSH klíče",
        [".gnupg"] = "klíče GnuPG",
    };

    public static string UserProfileRoot() =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static List<(Scope Scope, string Path)> AppDataRoots()
    {
        var profile = UserProfileRoot();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(local)) local = System.IO.Path.Combine(profile, "AppData", "Local");
        if (string.IsNullOrWhiteSpace(roaming)) roaming = System.IO.Path.Combine(profile, "AppData", "Roaming");
        return [(Scope.Local, local), (Scope.Roaming, roaming), (Scope.Profile, profile)];
    }

    public static bool IsUnderAppData(string path)
    {
        foreach (var (_, root) in AppDataRoots().Where(r => r.Scope != Scope.Profile))
        {
            if (Util.StartsWithCi(path, root)) return true;
        }
        return false;
    }

    public static bool IsUnderProfile(string path) =>
        Util.StartsWithCi(path, UserProfileRoot());

    public static string? ProfileBlockReason(string name)
    {
        if (ProfileBlocked.TryGetValue(name, out var reason)) return reason;
        if (name.StartsWith("onedrive", StringComparison.OrdinalIgnoreCase))
            return "synchronizovaná složka OneDrive - přesun by rozbil sync";
        if (name.StartsWith("ntuser", StringComparison.OrdinalIgnoreCase))
            return "registrové hives profilu (NTUSER.DAT)";
        return null;
    }

    public static bool IsMovableSource(string path)
    {
        if (IsUnderAppData(path)) return true;
        var profile = UserProfileRoot();
        if (!IsUnderProfile(path) || Util.PathsEq(path, profile)) return false;
        var relative = System.IO.Path.GetRelativePath(profile, path);
        if (relative.Contains('\\')) return false;
        return ProfileBlockReason(relative) is null;
    }

    public static FolderState Classify(string path, Scope scope)
    {
        bool isReparse = Win32.IsReparsePoint(path);
        if (isReparse)
        {
            var target = Win32.ReparseTarget(path);
            if (target is null) return new FolderState.Broken("reparse point bez čitelného cíle");
            return Directory.Exists(target)
                ? new FolderState.Junction(target, true)
                : new FolderState.Broken($"cíl {target} neexistuje");
        }
        if (!Directory.Exists(path)) return new FolderState.Missing();
        return new FolderState.Local();
    }

    public static FolderState ClassifyScoped(string path, Scope scope)
    {
        if (scope == Scope.Profile)
        {
            var reason = ProfileBlockReason(System.IO.Path.GetFileName(path));
            if (reason is not null) return new FolderState.Blocked(reason);
        }
        return Classify(path, scope);
    }

    static bool NoFollowIsDir(string path)
    {
        if (Win32.IsReparsePoint(path))
        {
            var target = Win32.ReparseTarget(path);
            if (target is null) return true;
            return Directory.Exists(target);
        }
        return Directory.Exists(path);
    }

    public static List<FolderEntry> Scan(IReadOnlyList<MovedEntry> managed, Config config,
        Action<ScanProgress> progress, CancellationToken cancel, out long elapsedMs)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var managedSources = managed.ToDictionary(e => Util.NormalizePath(e.source), e => e);

        var candidates = new List<(string Name, Scope Scope, string Path)>();
        foreach (var (scope, root) in AppDataRoots())
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var path in Directory.EnumerateDirectories(root))
                {
                    if (cancel.IsCancellationRequested) break;
                    if (!NoFollowIsDir(path)) continue;
                    candidates.Add((System.IO.Path.GetFileName(path), scope, path));
                }
            }
            catch
            {
                // unreadable root is skipped
            }
        }

        int total = candidates.Count;
        int done = 0;
        ulong scannedBytes = 0;
        var results = new FolderEntry[candidates.Count];
        var gate = new object();

        Parallel.For(0, candidates.Count, new ParallelOptions { CancellationToken = CancellationToken.None }, i =>
        {
            var (name, scope, path) = candidates[i];
            var state = ClassifyScoped(path, scope);
            ulong size = 0, files = 0;
            if (state is FolderState.Local)
            {
                var tree = FsUtil.DirSize(path);
                size = tree.Bytes;
                files = tree.Files;
            }
            else if (state is FolderState.Junction junction && managedSources.TryGetValue(Util.NormalizePath(path), out var entry))
            {
                size = entry.bytes;
            }

            bool isManaged = managedSources.ContainsKey(Util.NormalizePath(path));
            results[i] = new FolderEntry
            {
                Name = name,
                Scope = scope,
                Path = path,
                Size = size,
                Files = files,
                State = state,
                Managed = isManaged,
            };

            lock (gate)
            {
                done++;
                scannedBytes += size;
                if (progress is not null && (cancel.IsCancellationRequested || done % 4 == 0 || done == total))
                    progress(new ScanProgress(total, done, scannedBytes, name));
            }
        });

        var entries = results.Where(r => r is not null).ToList();

        foreach (var entry in config.Entries)
        {
            if (entries.Any(e => Util.PathsEq(e.Path, entry.source))) continue;
            entries.Add(new FolderEntry
            {
                Name = entry.name,
                Scope = Scopes.Parse(entry.scope, lenient: true),
                Path = entry.source,
                Size = entry.bytes,
                Files = 0,
                State = new FolderState.Missing(),
                Managed = true,
            });
        }

        entries.Sort((a, b) =>
        {
            int cmp = b.Size.CompareTo(a.Size);
            return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        elapsedMs = started.ElapsedMilliseconds;
        return entries;
    }
}
