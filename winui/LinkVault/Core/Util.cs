using System.Globalization;

namespace LinkVault.Core;

public static class Util
{
    public static string HumanSize(ulong bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        if (unit == 0) return $"{bytes} B";
        return value.ToString(value >= 100 ? "0" : "0.00", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    public static string ShortSize(ulong bytes)
    {
        string[] units = ["B", "K", "M", "G", "T"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        if (unit == 0) return $"{bytes}B";
        return value.ToString(value >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture) + units[unit];
    }

    public static double Percent(ulong part, ulong total) => total == 0 ? 0 : Math.Min(1.0, (double)part / total);

    public static long UnixNow() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static string HumanAge(long movedAt)
    {
        if (movedAt <= 0) return "neznámo";
        long diff = UnixNow() - movedAt;
        if (diff < 0) return "právě teď";
        if (diff < 60) return "právě teď";
        if (diff < 3600)
        {
            long m = diff / 60;
            return m == 1 ? "před 1 minutou" : $"před {m} minutami";
        }
        if (diff < 86400)
        {
            long h = diff / 3600;
            return h == 1 ? "před 1 hodinou" : $"před {h} hodinami";
        }
        long days = diff / 86400;
        if (days < 30) return days == 1 ? "před 1 dnem" : $"před {days} dny";
        long months = days / 30;
        return months == 1 ? "před 1 měsícem" : $"před {months} měsíci";
    }

    public static string DriveOf(string path)
    {
        var full = Path.GetFullPath(path);
        return Path.GetPathRoot(full)?.TrimEnd('\\').ToUpperInvariant() ?? full.ToUpperInvariant();
    }

    public static string VolumeRoot(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        return string.IsNullOrEmpty(root) ? path : root;
    }

    public static bool SameVolume(string a, string b) => DriveOf(a) == DriveOf(b);

    public static string NormalizePath(string path)
    {
        var s = path;
        if (s.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) s = @"\\" + s[8..];
        else if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s[4..];
        s = s.Replace('/', '\\').TrimEnd('\\');
        return s.ToLowerInvariant();
    }

    public static bool StartsWithCi(string path, string prefix) =>
        path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    public static bool PathsEq(string a, string b) => NormalizePath(a) == NormalizePath(b);

    public static string SanitizeComponent(string name)
    {
        var chars = name.Select(c => c < 32 || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray();
        var s = new string(chars).Trim().TrimEnd('.');
        return s.Length == 0 ? "unnamed" : s;
    }

    public static string EllipsizeMiddle(string text, int maxChars)
    {
        var t = text.Replace('\n', ' ');
        if (t.Length <= maxChars) return t;
        if (maxChars <= 3) return t[..maxChars];
        int keep = maxChars - 3;
        int head = keep / 2;
        int tail = keep - head;
        return t[..head] + "..." + t[^tail..];
    }
}
