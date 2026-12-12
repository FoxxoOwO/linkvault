namespace LinkVault.Core;

public enum Phase
{
    Preflight, Copy, Verify, Backup, Link, VerifyLink, Cleanup, Restore,
}

public static class PhaseNames
{
    public static string Label(this Phase phase) => phase switch
    {
        Phase.Preflight => "Kontrola",
        Phase.Copy => "Kopírování",
        Phase.Verify => "Ověření kopie",
        Phase.Backup => "Záloha originálu",
        Phase.Link => "Vytváření junction",
        Phase.VerifyLink => "Ověření odkazu",
        Phase.Cleanup => "Úklid",
        _ => "Navracení na C:",
    };
}

public enum Level { Info, Good, Warn, Error }

public sealed record MoveResult(MovedEntry? Entry, string? Error, IReadOnlyList<string> Warnings);

public static class Relocator
{
    public const ulong FreeSpaceMargin = 256UL * 1024 * 1024;

    public static string PreviewTarget(Config config, Scope scope, string name) =>
        Path.Combine(config.TargetRoot, scope.DirName(), Util.SanitizeComponent(name));

    public static string BackupPath(string source)
    {
        var path = source.TrimEnd('\\') + ".bak";
        if (!Directory.Exists(path) && !File.Exists(path)) return path;
        return $"{source.TrimEnd('\\')}.{Util.UnixNow()}.bak";
    }

    public static MoveResult MoveFolder(Config config, string rawSource, bool keepBackup,
        Action<Phase> phase, Action<Level, string> log, Action<ulong, ulong> progress, CancellationToken cancel)
    {
        var warnings = new List<string>();
        var source = rawSource.TrimEnd('\\');
        var name = Path.GetFileName(source);
        var emit = phase;

        try
        {
            emit(Phase.Preflight);
            if (!Directory.Exists(source)) return Fail($"zdroj neexistuje: {source}");
            if (Win32.IsReparsePoint(source)) return Fail("zdroj už je odkaz (junction) - není co přesouvat");
            if (!Scanner.IsMovableSource(source)) return Fail("tuto složku nelze přesouvat (chráněná systémová složka)");
            if (string.IsNullOrWhiteSpace(config.TargetRoot)) return Fail("není nastaven cílový adresář");

            if (Util.SameVolume(source, config.TargetRoot))
                return Fail($"cíl {config.TargetRoot} je na stejném disku jako zdroj - přesun nemá smysl");

            var tree = FsUtil.DirSize(source);
            var size = tree.Bytes;
            if (tree.Files == 0) warnings.Add("složka je prázdná");
            log(Level.Info, $"{name}: {Util.HumanSize(size)} v {tree.Files} souborech");

            var target = PreviewTarget(config, Scopes.Parse(ScopeName(config, source)), name);
            if (Directory.Exists(target) || File.Exists(target)) return Fail($"cílový adresář už existuje: {target}");
            if (Win32.IsReparsePoint(target)) return Fail($"cílový adresář už existuje: {target}");

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            var free = Win32.AvailableSpace(config.TargetRoot);
            if (free < size + FreeSpaceMargin)
                return Fail($"na cílovém disku není dost místa (potřeba {Util.HumanSize(size)}, volno {Util.HumanSize(free)})");

            if (cancel.IsCancellationRequested) return Fail("přesun byl zrušen");

            emit(Phase.Copy);
            var copy = FsUtil.CopyTree(source, target, (done, rel) => progress(done, size), cancel);
            if (copy.Cancelled)
            {
                FsUtil.RemoveQuiet(target);
                return Fail("kopírování bylo zrušeno");
            }
            if (copy.Aborted)
            {
                FsUtil.RemoveQuiet(target);
                return Fail(copy.Fatal ?? "kopírování selhalo");
            }
            if (copy.SkippedLinks > 0)
                warnings.Add($"{copy.SkippedLinks} vnořených odkazů bylo přeskočeno (nebyly zkopírovány)");
            if (copy.Errors > 0)
            {
                FsUtil.RemoveQuiet(target);
                return Fail($"{copy.Errors} souborů se nepodařilo zkopírovat - cíl byl uklizen, originál zůstal nedotčen");
            }

            emit(Phase.Verify);
            if (!FsUtil.VerifySame(source, target, out var verifyError))
            {
                FsUtil.RemoveQuiet(target);
                return Fail($"{verifyError} - cíl byl uklizen, originál zůstal nedotčen");
            }
            log(Level.Good, "kopie ověřena (velikost i počet souborů)");

            emit(Phase.Backup);
            var backup = BackupPath(source);
            try
            {
                Directory.Move(source, backup);
            }
            catch (Exception ex)
            {
                FsUtil.RemoveQuiet(target);
                return Fail($"zálohu originálu nelze vytvořit: {ex.Message}");
            }

            emit(Phase.Link);
            try
            {
                Win32.CreateJunction(source, target);
            }
            catch (Exception ex)
            {
                try
                {
                    Directory.Move(backup, source);
                }
                catch
                {
                    // keep going, the backup path is reported in the error
                }
                FsUtil.RemoveQuiet(target);
                return Fail($"vytvoření junction selhalo: {ex.Message}");
            }

            emit(Phase.VerifyLink);
            var linkTarget = Win32.ReparseTarget(source);
            bool linkOk = linkTarget is not null && Util.PathsEq(linkTarget, target);
            bool probeOk = false;
            string probeError = "";
            if (linkOk)
            {
                try
                {
                    probeOk = FsUtil.LinkProbe(source, out probeError);
                }
                catch (Exception ex)
                {
                    probeError = ex.Message;
                }
            }

            if (!linkOk || !probeOk)
            {
                var reason = linkOk ? $"test zápisu selhal: {probeError}" : "odkaz neukazuje na cíl";
                try
                {
                    if (Directory.Exists(source) && Win32.IsReparsePoint(source)) Win32.RemoveJunction(source);
                }
                catch
                {
                    // continue with rollback
                }
                try
                {
                    Directory.Delete(source, false);
                }
                catch
                {
                    // continue with rollback
                }
                try
                {
                    Directory.Move(backup, source);
                }
                catch
                {
                    // backup stays next to the folder
                }
                FsUtil.RemoveQuiet(target);
                return Fail($"{reason} - vše vráceno zpět, originál obnoven");
            }
            log(Level.Good, "junction aktivní a funkční");

            emit(Phase.Cleanup);
            if (keepBackup)
            {
                log(Level.Info, $"záloha ponechána: {backup}");
            }
            else
            {
                var removal = FsUtil.RemoveTree(backup, false, CancellationToken.None, _ => { });
                if (removal.Errors > 0)
                {
                    warnings.Add($"zálohu {backup} nelze celou smazat ({removal.Errors} chyb) - smažte ji ručně");
                }
                else
                {
                    backup = "";
                }
            }

            var entry = new MovedEntry
            {
                scope = Scopes.Parse(ScopeName(config, source)).DirName(),
                name = name,
                source = source,
                target = target,
                bytes = size,
                moved_at = Util.UnixNow(),
            };
            log(Level.Good, $"hotovo: {Util.HumanSize(size)} uvolněno na C:, data jsou v {target}");
            return new MoveResult(entry, null, warnings);
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }

        MoveResult Fail(string message) => new(null, message, warnings);
    }

    static string ScopeName(Config config, string source)
    {
        foreach (var (scope, root) in Scanner.AppDataRoots())
        {
            if (Util.StartsWithCi(source, root) && !Util.PathsEq(source, root)) return scope.DirName();
        }
        return Scope.Profile.DirName();
    }

    public static (bool Ok, string? Error) Restore(Config config, MovedEntry entry, bool deleteTarget,
        Action<Phase> phase, Action<Level, string> log, Action<ulong, ulong> progress, CancellationToken cancel)
    {
        var source = entry.source;
        var target = entry.target;
        var name = entry.name;

        try
        {
            phase(Phase.Restore);
            if (!Util.PathsEq(Win32.ReparseTarget(source) ?? "", target))
                return Fail($"{source} není junction - nelze vrátit (možná už bylo vráceno)");
            if (!Directory.Exists(target)) return Fail($"data na cíli chybí: {target}");
            if (!Scanner.IsMovableSource(source)) return Fail("tuto složku nelze přesouvat (chráněná systémová složka)");

            var tree = FsUtil.DirSize(target);
            var free = Win32.AvailableSpace(source);
            if (free < tree.Bytes + FreeSpaceMargin)
                return Fail($"na C: není dost místa (potřeba {Util.HumanSize(tree.Bytes)}, volno {Util.HumanSize(free)})");

            var temp = Path.Combine(Path.GetDirectoryName(source.TrimEnd('\\'))!,
                $".linkvault-restore-{Util.SanitizeComponent(name)}");
            if (Directory.Exists(temp)) FsUtil.RemoveQuiet(temp);
            Directory.CreateDirectory(temp);

            var copy = FsUtil.CopyTree(target, temp, (done, rel) => progress(done, tree.Bytes), cancel);
            string? abortReason = copy.Cancelled ? "kopírování bylo zrušeno"
                : copy.Aborted ? copy.Fatal ?? "kopírování selhalo"
                : copy.Errors > 0 ? $"{copy.Errors} souborů se nepodařilo zkopírovat"
                : null;
            if (abortReason is null && !FsUtil.VerifySame(target, temp, out var verifyError)) abortReason = verifyError;
            if (abortReason is not null)
            {
                FsUtil.RemoveQuiet(temp);
                return Fail($"{abortReason}; odkaz na {source} zůstal nedotčen");
            }

            Win32.RemoveJunction(source);
            try
            {
                Directory.Move(temp, source);
            }
            catch (Exception ex)
            {
                FsUtil.RemoveQuiet(temp);
                try
                {
                    Win32.CreateJunction(source, target);
                }
                catch
                {
                    // the junction is gone, data still exist on the target
                }
                return Fail($"nelze obnovit {source}: {ex.Message} - odkaz byl obnoven, data zůstala na cíli");
            }

            log(Level.Good, $"obnoveno: {source} ({tree.Files} souborů) na {Util.DriveOf(source)}");
            if (deleteTarget)
            {
                var removal = FsUtil.RemoveTree(target, false, CancellationToken.None, _ => { });
                if (removal.Errors == 0)
                    log(Level.Good, $"data na cíli smazána ({Util.HumanSize(removal.Bytes)})");
                else
                    log(Level.Warn, $"data na cíli nelze zcela smazat ({removal.Errors} chyb): {target}");
            }
            else
            {
                log(Level.Info, $"data na cíli ponechána: {target}");
            }

            config.RemoveEntry(source);
            return (true, null);
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }

        (bool, string?) Fail(string message)
        {
            log(Level.Error, message);
            return (false, message);
        }
    }
}
