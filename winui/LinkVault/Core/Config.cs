using Tomlyn;

namespace LinkVault.Core;

public sealed class MovedEntry
{
    public string scope { get; set; } = "Local";
    public string name { get; set; } = "";
    public string source { get; set; } = "";
    public string target { get; set; } = "";
    public ulong bytes { get; set; }
    public long moved_at { get; set; }
}

public sealed class ConfigModel
{
    public long version { get; set; } = Config.Version;
    public string target_root { get; set; } = "";
    public bool keep_backup { get; set; }
    public bool clean_logs { get; set; } = true;
    public List<MovedEntry> entries { get; set; } = [];
}

public sealed class Config
{
    public const int Version = 1;

    public long version = Version;
    public string TargetRoot = "";
    public bool KeepBackup;
    public bool CleanLogs = true;
    public List<MovedEntry> Entries = [];

    public static string Path =>
        System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "LinkVault", "config.toml");

    public static (Config config, string? warning) Load()
    {
        var config = new Config { TargetRoot = DefaultTargetRoot() };
        if (!File.Exists(Path)) return (config, null);
        try
        {
            var model = TomlSerializer.Deserialize<ConfigModel>(File.ReadAllText(Path)) ?? throw new InvalidDataException("prázdný soubor");
            config.version = model.version == 0 ? Version : model.version;
            config.TargetRoot = string.IsNullOrWhiteSpace(model.target_root) ? DefaultTargetRoot() : model.target_root;
            config.KeepBackup = model.keep_backup;
            config.CleanLogs = model.clean_logs;
            config.Entries = model.entries ?? [];
            config.Entries.RemoveAll(e => string.IsNullOrWhiteSpace(e.source) || string.IsNullOrWhiteSpace(e.target));
            config.Entries.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            return (config, null);
        }
        catch (Exception ex)
        {
            return (config, $"config.toml nelze načíst ({ex.Message}) - používám výchozí nastavení");
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var model = new ConfigModel
            {
                version = Version,
                target_root = TargetRoot,
                keep_backup = KeepBackup,
                clean_logs = CleanLogs,
                entries = Entries,
            };
            File.WriteAllText(Path, TomlSerializer.Serialize(model));
        }
        catch
        {
            // saving must never crash the UI
        }
    }

    public void AddEntry(MovedEntry entry)
    {
        var normalized = Util.NormalizePath(entry.source);
        Entries.RemoveAll(e => Util.NormalizePath(e.source) == normalized);
        Entries.Add(entry);
        Entries.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
    }

    public void RemoveEntry(string source)
    {
        var normalized = Util.NormalizePath(source);
        Entries.RemoveAll(e => Util.NormalizePath(e.source) == normalized);
    }

    public MovedEntry? EntryFor(string path)
    {
        var normalized = Util.NormalizePath(path);
        return Entries.FirstOrDefault(e => Util.NormalizePath(e.source) == normalized);
    }

    public ulong TotalMovedBytes() => Entries.Aggregate(0UL, (sum, e) => sum + e.bytes);

    public string TargetFor(string scope, string name) =>
        System.IO.Path.Combine(TargetRoot, scope, Util.SanitizeComponent(name));

    public static string DefaultTargetRoot()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                var letter = drive.Name.TrimEnd('\\').ToUpperInvariant();
                if (letter == "C:") continue;
                return System.IO.Path.Combine(drive.Name, "AppDataMoved");
            }
            catch
            {
                // skip unreadable drives
            }
        }
        return @"D:\AppDataMoved";
    }

    public static List<string> FixedDrives() =>
        DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed)
            .Select(d => d.Name.TrimEnd('\\').ToUpperInvariant())
            .ToList();
}
