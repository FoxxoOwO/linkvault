namespace LinkVault.Core;

public enum CacheKind
{
    Cache, CodeCache, GpuCache, DawnCache, DawnGraphiteCache, DawnWebGpuCache, GrShaderCache,
    ShaderCache, CachedData, CacheStorage, Crashpad, BlobStorage, Logs,
}

public static class CacheKindNames
{
    public static string Label(this CacheKind kind) => kind switch
    {
        CacheKind.Cache => "Cache",
        CacheKind.CodeCache => "Code Cache",
        CacheKind.GpuCache => "GPUCache",
        CacheKind.DawnCache => "DawnCache",
        CacheKind.DawnGraphiteCache => "DawnGraphiteCache",
        CacheKind.DawnWebGpuCache => "DawnWebGPUCache",
        CacheKind.GrShaderCache => "GrShaderCache",
        CacheKind.ShaderCache => "ShaderCache",
        CacheKind.CachedData => "CachedData",
        CacheKind.CacheStorage => "CacheStorage",
        CacheKind.Crashpad => "Crashpad",
        CacheKind.BlobStorage => "Blob Storage",
        _ => "Logs",
    };
}

public sealed class CacheTarget
{
    public required string App { get; init; }
    public required CacheKind Kind { get; init; }
    public required string Path { get; init; }
    public ulong Size { get; set; }
    public ulong Files { get; set; }
    public bool Selected { get; set; } = true;
    public bool IsLink { get; init; }
}

public sealed class CleanReport
{
    public ulong Freed;
    public ulong Deleted;
    public ulong Errors;
    public ulong SkippedLinks;
    public bool Cancelled;
    public ulong Dirs;
    public List<string> ErrorDetails { get; } = [];
    public bool Success => Errors == 0 && !Cancelled;
}

public static class Cleaner
{
    public const int MaxErrors = 40;

    public static CacheKind? KindOf(string name, bool includeLogs)
    {
        var lower = name.ToLowerInvariant();
        return lower switch
        {
            "cache" => CacheKind.Cache,
            "code cache" => CacheKind.CodeCache,
            "gpucache" => CacheKind.GpuCache,
            "dawncache" => CacheKind.DawnCache,
            "dawngraphitecache" => CacheKind.DawnGraphiteCache,
            "dawnwebgpucache" => CacheKind.DawnWebGpuCache,
            "grshadercache" => CacheKind.GrShaderCache,
            "shadercache" or "shader_cache" => CacheKind.ShaderCache,
            "cacheddata" => CacheKind.CachedData,
            "cachestorage" => CacheKind.CacheStorage,
            "crashpad" => CacheKind.Crashpad,
            "blob_storage" => CacheKind.BlobStorage,
            "logs" or "log" => includeLogs ? CacheKind.Logs : null,
            _ => null,
        };
    }

    public static List<CacheTarget> Scan(bool includeLogs, CancellationToken cancel, Action<int, string> progress)
    {
        var candidates = new List<CacheTarget>();
        int rootsDone = 0;

        foreach (var (_, root) in Scanner.AppDataRoots().Where(r => r.Scope != Scope.Profile))
        {
            if (!Directory.Exists(root)) continue;
            Walk(root, 0, root);
            rootsDone++;
            progress?.Invoke(rootsDone, System.IO.Path.GetFileName(root));
        }

        void Walk(string dir, int depth, string root)
        {
            if (cancel.IsCancellationRequested) return;
            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(dir);
            }
            catch
            {
                return;
            }

            foreach (var child in children)
            {
                if (cancel.IsCancellationRequested) return;
                var name = System.IO.Path.GetFileName(child);
                var kind = KindOf(name, includeLogs);
                bool isLink = Win32.IsReparsePoint(child);
                if (kind is not null)
                {
                    candidates.Add(new CacheTarget
                    {
                        App = AppOwner(root, child),
                        Kind = kind.Value,
                        Path = child,
                        IsLink = isLink,
                    });
                    continue; // never descend into cache folders
                }
                if (depth + 1 < 4) Walk(child, depth + 1, root);
            }
        }

        Parallel.For(0, candidates.Count, i =>
        {
            if (candidates[i].IsLink) return;
            var tree = FsUtil.DirSize(candidates[i].Path);
            candidates[i].Size = tree.Bytes;
            candidates[i].Files = tree.Files;
        });

        candidates.Sort((a, b) =>
        {
            int cmp = b.Size.CompareTo(a.Size);
            return cmp != 0 ? cmp : string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
        });
        return candidates;
    }

    static string AppOwner(string root, string path)
    {
        var relative = System.IO.Path.GetRelativePath(root, path);
        var parts = relative.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        if (parts[0].StartsWith('.') || string.Equals(parts[0], "Packages", StringComparison.OrdinalIgnoreCase))
        {
            return parts.Length > 1 ? $"{parts[0]}\\{parts[1]}" : parts[0];
        }
        return parts[0];
    }

    public static CleanReport Clean(List<CacheTarget> targets, CancellationToken cancel,
        Action<ulong, int, string> progress)
    {
        var report = new CleanReport();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;

        foreach (var target in targets)
        {
            index++;
            if (cancel.IsCancellationRequested)
            {
                report.Cancelled = true;
                break;
            }
            if (!Directory.Exists(target.Path)) continue;
            if (!Scanner.IsUnderAppData(target.Path))
            {
                AddError(report, $"{target.Path}: mimo AppData, přeskakuji");
                continue;
            }
            if (Win32.IsReparsePoint(target.Path))
            {
                report.SkippedLinks++;
                continue;
            }
            if (!seen.Add(Util.NormalizePath(target.Path))) continue;

            var result = FsUtil.EmptyDir(target.Path, cancel, freed =>
                progress?.Invoke(report.Freed + freed, index, target.App));
            report.Freed += result.Bytes;
            report.Deleted += result.Deleted;
            report.Errors += result.Errors;
            report.Cancelled |= result.Cancelled;
            report.Dirs++;
            if (result.Errors > 0)
                AddError(report, $"{target.Path}: {result.Errors} položek nelze smazat");
            progress?.Invoke(report.Freed, index, target.App);
        }

        if (report.Errors > Cleaner.MaxErrors)
        {
            var extra = report.Errors - Cleaner.MaxErrors;
            report.ErrorDetails.RemoveRange(Cleaner.MaxErrors, report.ErrorDetails.Count - Cleaner.MaxErrors);
            report.ErrorDetails.Add($"... a {extra} dalších chyb (soubory jsou pravděpodobně zamčené)");
        }

        return report;
    }

    static void AddError(CleanReport report, string message)
    {
        if (report.ErrorDetails.Count < MaxErrors + 1) report.ErrorDetails.Add(message);
    }

    public static ulong TotalSelected(IEnumerable<CacheTarget> targets) =>
        targets.Where(t => t.Selected).Aggregate(0UL, (sum, t) => sum + t.Size);
}
