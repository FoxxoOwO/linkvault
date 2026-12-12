using System.Diagnostics;

namespace LinkVault.Core;

public readonly record struct TreeSize(ulong Bytes, ulong Files, ulong Dirs);

public sealed class CopyOutcome
{
    public ulong Bytes;
    public ulong Files;
    public ulong Errors;
    public ulong SkippedLinks;
    public bool Cancelled;
    public bool Aborted;
    public string? Fatal;
}

public sealed class RemoveOutcome
{
    public ulong Bytes;
    public ulong Deleted;
    public ulong Errors;
    public bool Cancelled;
}

public static class FsUtil
{
    public static TreeSize DirSize(string path)
    {
        ulong bytes = 0, files = 0, dirs = 0;
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            dirs++;
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(current);
            }
            catch
            {
                continue;
            }
            foreach (var entry in entries)
            {
                try
                {
                    var info = new FileInfo(entry);
                    if ((info.Attributes & FileAttributes.Directory) != 0)
                    {
                        if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(entry);
                    }
                    else
                    {
                        bytes += (ulong)info.Length;
                        files++;
                    }
                }
                catch
                {
                    // unreadable entries are skipped, like the Rust walker
                }
            }
        }
        return new TreeSize(bytes, files, dirs);
    }

    public static bool VerifySame(string source, string target, out string error)
    {
        var a = DirSize(source);
        var b = DirSize(target);
        if (a.Bytes == b.Bytes && a.Files == b.Files)
        {
            error = "";
            return true;
        }
        error = $"ověření selhalo: zdroj {a.Bytes} B / {a.Files} souborů, kopie {b.Bytes} B / {b.Files} souborů";
        return false;
    }

    public static CopyOutcome CopyTree(string source, string target, Action<ulong, string> progress, CancellationToken cancel)
    {
        var outcome = new CopyOutcome();
        var clock = Stopwatch.StartNew();
        ulong sinceLast = 0;

        Directory.CreateDirectory(target);
        var stack = new Stack<(string From, string To, int Depth)>();
        stack.Push((source, target, 0));

        try
        {
            while (stack.Count > 0)
            {
                if (cancel.IsCancellationRequested)
                {
                    outcome.Cancelled = true;
                    return outcome;
                }

                var (from, to, depth) = stack.Pop();
                foreach (var sourceEntry in Directory.EnumerateFileSystemEntries(from))
                {
                    if (cancel.IsCancellationRequested)
                    {
                        outcome.Cancelled = true;
                        return outcome;
                    }

                    var name = Path.GetFileName(sourceEntry);
                    var destination = Path.Combine(to, name);
                    try
                    {
                        var attrs = File.GetAttributes(sourceEntry);
                        if ((attrs & FileAttributes.ReparsePoint) != 0 && depth > 0)
                        {
                            outcome.SkippedLinks++;
                            continue;
                        }
                        if ((attrs & FileAttributes.Directory) != 0)
                        {
                            Directory.CreateDirectory(destination);
                            stack.Push((sourceEntry, destination, depth + 1));
                        }
                        else
                        {
                            File.Copy(sourceEntry, destination, false);
                            var length = (ulong)new FileInfo(destination).Length;
                            outcome.Bytes += length;
                            outcome.Files++;
                            sinceLast += length;
                            if (sinceLast > 64UL * 1024 * 1024 || clock.ElapsedMilliseconds > 120)
                            {
                                progress(outcome.Bytes, Path.GetRelativePath(source, destination));
                                sinceLast = 0;
                                clock.Restart();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        outcome.Errors++;
                        if (IsDiskFull(ex))
                        {
                            outcome.Aborted = true;
                            outcome.Fatal = "na cílovém disku došlo místo";
                            return outcome;
                        }
                    }
                }
            }

            progress(outcome.Bytes, "");
            return outcome;
        }
        catch (Exception ex)
        {
            outcome.Aborted = true;
            outcome.Fatal = ex.Message;
            return outcome;
        }
    }

    static bool IsDiskFull(Exception ex) => (ex.HResult & 0xFFFF) is 112 or 39;

    public static RemoveOutcome RemoveTree(string path, bool keepRoot, CancellationToken cancel, Action<ulong> progress)
    {
        var outcome = new RemoveOutcome();
        if (!Directory.Exists(path) && !File.Exists(path)) return outcome;

        if (Win32.IsReparsePoint(path))
        {
            try
            {
                Win32.RemoveJunction(path);
            }
            catch
            {
                outcome.Errors++;
            }
            return outcome;
        }

        var filesThenDirs = new List<(string Path, bool IsDir)>();
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            try
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(current))
                {
                    var attrs = File.GetAttributes(entry);
                    if ((attrs & FileAttributes.Directory) != 0)
                    {
                        stack.Push(entry);
                        filesThenDirs.Add((entry, true));
                    }
                    else
                    {
                        filesThenDirs.Add((entry, false));
                    }
                }
            }
            catch
            {
                outcome.Errors++;
            }
        }

        foreach (var (entry, isDir) in filesThenDirs.AsEnumerable().Reverse())
        {
            if (cancel.IsCancellationRequested)
            {
                outcome.Cancelled = true;
                return outcome;
            }

            try
            {
                if (isDir)
                {
                    if (Win32.IsReparsePoint(entry)) Win32.RemoveJunction(entry);
                    else Directory.Delete(entry, false);
                }
                else
                {
                    var size = (ulong)new FileInfo(entry).Length;
                    try
                    {
                        File.Delete(entry);
                    }
                    catch
                    {
                        Win32.MakeWritable(entry);
                        File.Delete(entry);
                    }
                    outcome.Bytes += size;
                    outcome.Deleted++;
                    progress(outcome.Bytes);
                }
            }
            catch
            {
                outcome.Errors++;
            }
        }

        if (!keepRoot)
        {
            if (cancel.IsCancellationRequested)
            {
                outcome.Cancelled = true;
                return outcome;
            }
            try
            {
                Directory.Delete(path, false);
            }
            catch
            {
                outcome.Errors++;
            }
        }

        return outcome;
    }

    public static RemoveOutcome EmptyDir(string path, CancellationToken cancel, Action<ulong> progress)
    {
        var outcome = new RemoveOutcome();
        if (!Directory.Exists(path)) return outcome;
        if (Win32.IsReparsePoint(path))
        {
            outcome.Errors++;
            return outcome;
        }

        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(path))
            {
                var attrs = File.GetAttributes(entry);
                var result = ((attrs & FileAttributes.Directory) != 0)
                    ? RemoveTree(entry, false, cancel, progress)
                    : RemoveFile(entry, cancel, progress);
                outcome.Bytes += result.Bytes;
                outcome.Deleted += result.Deleted;
                outcome.Errors += result.Errors;
                outcome.Cancelled |= result.Cancelled;
            }
        }
        catch
        {
            outcome.Errors++;
        }

        return outcome;
    }

    static RemoveOutcome RemoveFile(string path, CancellationToken cancel, Action<ulong> progress)
    {
        var outcome = new RemoveOutcome();
        if (cancel.IsCancellationRequested)
        {
            outcome.Cancelled = true;
            return outcome;
        }
        try
        {
            var size = (ulong)new FileInfo(path).Length;
            try
            {
                File.Delete(path);
            }
            catch
            {
                Win32.MakeWritable(path);
                File.Delete(path);
            }
            outcome.Bytes += size;
            outcome.Deleted++;
            progress(outcome.Bytes);
        }
        catch
        {
            outcome.Errors++;
        }
        return outcome;
    }

    public static bool LinkProbe(string dir, out string error)
    {
        error = "";
        var probe = Path.Combine(dir, ".pathmover_probe");
        try
        {
            File.WriteAllText(probe, "probe");
            if (!File.Exists(probe))
            {
                error = "soubor záložního testu nebyl nalezen";
                return false;
            }
            File.Delete(probe);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static void RemoveQuiet(string path)
    {
        try
        {
            if (Directory.Exists(path)) RemoveTree(path, false, CancellationToken.None, _ => { });
        }
        catch
        {
            // best effort
        }
    }
}
