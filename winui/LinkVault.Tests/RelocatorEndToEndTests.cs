using LinkVault.Core;
using Xunit;

namespace LinkVault.Tests;

/// <summary>
/// End-to-end move/restore against the real filesystem. Uses a throwaway folder inside
/// AppData\Local and needs a second fixed drive (D:) for the junction target.
/// </summary>
public class RelocatorEndToEndTests
{
    const string Target = @"D:\AppDataMoved";

    [Fact]
    public void MoveThenRestoreRoundTrips()
    {
        if (!Directory.Exists(@"D:\")) return; // no second volume available

        var name = "LinkVaultE2E-" + Guid.NewGuid().ToString("N")[..8];
        var source = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
        Directory.CreateDirectory(Path.Combine(source, "nested"));
        File.WriteAllText(Path.Combine(source, "a.txt"), "hello");
        File.WriteAllText(Path.Combine(source, "nested", "b.txt"), "world!");

        var config = new Config { TargetRoot = Target };
        var logs = new List<string>();
        var warnings = new List<string>();

        try
        {
            var move = Relocator.MoveFolder(config, source, false,
                _ => { }, (level, message) => { logs.Add(message); if (level == Level.Warn) warnings.Add(message); },
                (_, _) => { }, CancellationToken.None);

            Assert.Null(move.Error);
            Assert.NotNull(move.Entry);
            var entry = move.Entry!;
            Assert.Equal(source, entry.source);
            Assert.True(Win32.IsReparsePoint(source), "source must become a junction");
            Assert.Equal(entry.target, Win32.ReparseTarget(source));
            Assert.True(File.Exists(Path.Combine(entry.target, "nested", "b.txt")));

            var restore = Relocator.Restore(config, entry, true,
                _ => { }, (_, message) => logs.Add(message), (_, _) => { }, CancellationToken.None);

            Assert.True(restore.Ok, restore.Error);
            Assert.False(Win32.IsReparsePoint(source), "junction must be gone");
            Assert.True(File.Exists(Path.Combine(source, "nested", "b.txt")));
            Assert.False(Directory.Exists(entry.target), "target data should be deleted");
            Assert.Null(config.EntryFor(source));
        }
        finally
        {
            if (Directory.Exists(source) && !Win32.IsReparsePoint(source)) Directory.Delete(source, true);
            if (Directory.Exists(source)) Win32.RemoveJunction(source);
        }
    }

    [Fact]
    public void MoveRefusesSameVolume()
    {
        var source = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinkVaultSameVolume");
        Directory.CreateDirectory(source);
        try
        {
            var config = new Config { TargetRoot = @"C:\AppDataMoved" };
            var result = Relocator.MoveFolder(config, source, false,
                _ => { }, (_, _) => { }, (_, _) => { }, CancellationToken.None);
            Assert.NotNull(result.Error);
            Assert.Contains("stejném disku", result.Error!);
        }
        finally
        {
            if (Directory.Exists(source)) Directory.Delete(source, true);
        }
    }
}
