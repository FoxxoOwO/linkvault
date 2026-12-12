using LinkVault.Core;
using Tomlyn;
using Xunit;

namespace LinkVault.Tests;

public class UtilTests
{
    [Theory]
    [InlineData(0UL, "0 B")]
    [InlineData(512UL, "512 B")]
    [InlineData(1024UL, "1.00 KB")]
    [InlineData(1536UL, "1.50 KB")]
    [InlineData(1048576UL, "1.00 MB")]
    public void HumanSizeFormats(ulong bytes, string expected) => Assert.Equal(expected, Util.HumanSize(bytes));

    [Theory]
    [InlineData(512UL, "512B")]
    [InlineData(1024UL, "1.0K")]
    [InlineData(20UL * 1024 * 1024 * 1024, "20G")]
    public void ShortSizeFormats(ulong bytes, string expected) => Assert.Equal(expected, Util.ShortSize(bytes));

    [Fact]
    public void SanitizeReplacesForbiddenChars()
    {
        Assert.Equal("a_b_c_d", Util.SanitizeComponent("a<b>c/d"));
        Assert.Equal("unnamed", Util.SanitizeComponent("  "));
        Assert.Equal("name", Util.SanitizeComponent("name."));
    }

    [Fact]
    public void NormalizeStripsPrefixAndSlashes()
    {
        Assert.Equal(@"c:\users\x", Util.NormalizePath(@"\\?\C:\Users\X\"));
        Assert.Equal(@"\\server\share", Util.NormalizePath(@"\\?\UNC\server\share\"));
    }

    [Fact]
    public void PathsCompareCaseInsensitively() =>
        Assert.True(Util.PathsEq(@"C:\Temp\A\", @"c:\temp\a"));

    [Fact]
    public void SameVolumeComparesDrives()
    {
        Assert.True(Util.SameVolume(@"C:\a", @"C:\b"));
        Assert.False(Util.SameVolume(@"C:\a", @"D:\b"));
    }

    [Fact]
    public void EllipsizeKeepsHeadAndTail()
    {
        var text = Util.EllipsizeMiddle("C:\\very\\long\\path\\with\\many\\segments", 20);
        Assert.Equal(20, text.Length);
        Assert.Contains("...", text);
        Assert.StartsWith("C:\\very", text);
    }

    [Fact]
    public void AgeSaysUnknownForZero() => Assert.Equal("neznámo", Util.HumanAge(0));

    [Fact]
    public void AgeUsesCzechPlurals()
    {
        Assert.Equal("právě teď", Util.HumanAge(Util.UnixNow() - 10));
        Assert.Equal("před 2 minutami", Util.HumanAge(Util.UnixNow() - 130));
        Assert.Equal("před 1 hodinou", Util.HumanAge(Util.UnixNow() - 3700));
    }
}

public class ConfigTests
{
    static ConfigModel Sample() => new()
    {
        target_root = @"D:\AppDataMoved",
        keep_backup = true,
        clean_logs = true,
        entries =
        [
            new MovedEntry
            {
                scope = "Local", name = "Slack", source = @"C:\Users\T\AppData\Local\Slack",
                target = @"D:\AppDataMoved\Local\Slack", bytes = 1234, moved_at = 1700000000,
            },
        ],
    };

    [Fact]
    public void RoundTripsThroughToml()
    {
        var toml = TomlSerializer.Serialize(Sample());
        Assert.Contains("target_root", toml);
        Assert.Contains("[[entries]]", toml);

        var back = TomlSerializer.Deserialize<ConfigModel>(toml)!;
        Assert.Equal(@"D:\AppDataMoved", back.target_root);
        Assert.True(back.keep_backup);
        Assert.Single(back.entries);
        Assert.Equal(1234UL, back.entries[0].bytes);
        Assert.Equal(1700000000, back.entries[0].moved_at);
    }

    [Fact]
    public void TargetForUsesScopeSubfolder()
    {
        var config = new Config { TargetRoot = @"D:\AppDataMoved" };
        Assert.Equal(@"D:\AppDataMoved\Roaming\Foo_bar_", config.TargetFor("Roaming", "Foo*bar?"));
        Assert.Equal(@"D:\AppDataMoved\Profile\Thing", config.TargetFor("Profile", "Thing"));
    }

    [Fact]
    public void EntriesDeDuplicateBySource()
    {
        var config = new Config();
        config.AddEntry(new MovedEntry { name = "a", source = @"C:\x\a", target = @"D:\a" });
        config.AddEntry(new MovedEntry { name = "a2", source = @"c:\X\A\", target = @"D:\b" });
        Assert.Single(config.Entries);
        Assert.Equal("a2", config.Entries[0].name);
        Assert.Equal(2UL, config.TotalMovedBytes() + 2);
        Assert.NotNull(config.EntryFor(@"C:\X\a\"));
    }
}

public class CleanerTests
{
    [Fact]
    public void RecognizesElectronCacheFolders()
    {
        Assert.Equal(CacheKind.Cache, Cleaner.KindOf("Cache", false));
        Assert.Equal(CacheKind.CodeCache, Cleaner.KindOf("Code Cache", false));
        Assert.Equal(CacheKind.GpuCache, Cleaner.KindOf("GPUCache", false));
        Assert.Equal(CacheKind.CacheStorage, Cleaner.KindOf("CacheStorage", false));
        Assert.Null(Cleaner.KindOf("logs", false));
        Assert.Equal(CacheKind.Logs, Cleaner.KindOf("logs", true));
        Assert.Null(Cleaner.KindOf("node_modules", true));
    }
}

public class ScannerTests
{
    [Theory]
    [InlineData("AppData")]
    [InlineData("Documents")]
    [InlineData(".ssh")]
    [InlineData("OneDrive")]
    [InlineData("NTUSER.DAT")]
    public void BlocksProtectedProfileFolders(string name) =>
        Assert.NotNull(Scanner.ProfileBlockReason(name));

    [Fact]
    public void AllowsOrdinaryProfileFolder() => Assert.Null(Scanner.ProfileBlockReason("Projects"));
}

public class FsUtilTests
{
    static string TempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "linkvault-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void CopyVerifyAndRemove()
    {
        var root = TempDir();
        var source = Path.Combine(root, "src");
        var target = Path.Combine(root, "dst");
        Directory.CreateDirectory(Path.Combine(source, "nested"));
        File.WriteAllText(Path.Combine(source, "a.txt"), "hello");
        File.WriteAllText(Path.Combine(source, "nested", "b.txt"), "world!");

        var tree = FsUtil.DirSize(source);
        Assert.Equal(2UL, tree.Files);
        Assert.Equal(11UL, tree.Bytes);

        var copy = FsUtil.CopyTree(source, target, (_, _) => { }, CancellationToken.None);
        Assert.Equal(0UL, copy.Errors);
        Assert.Equal(11UL, copy.Bytes);
        Assert.True(FsUtil.VerifySame(source, target, out var error), error);

        var removal = FsUtil.RemoveTree(target, false, CancellationToken.None, _ => { });
        Assert.Equal(0UL, removal.Errors);
        Assert.False(Directory.Exists(target));

        var emptied = FsUtil.EmptyDir(source, CancellationToken.None, _ => { });
        Assert.Equal(11UL, emptied.Bytes);
        Assert.True(Directory.Exists(source));
        Assert.Empty(Directory.EnumerateFileSystemEntries(source));

        Directory.Delete(root, true);
    }

    [Fact]
    public void CopyCancellationStops()
    {
        var root = TempDir();
        var source = Path.Combine(root, "src");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "hello");

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var copy = FsUtil.CopyTree(source, Path.Combine(root, "dst"), (_, _) => { }, cts.Token);
        Assert.True(copy.Cancelled);

        Directory.Delete(root, true);
    }
}
