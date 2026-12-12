using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LinkVault.Core;

public static class Win32
{
    public const uint FsctlSetReparsePoint = 0x000900A4;
    public const uint FsctlGetReparsePoint = 0x000900A8;
    public const uint IoReparseTagMountPoint = 0xA0000003;
    public const uint IoReparseTagSymlink = 0xA000000C;
    const uint FileAttributeReparsePoint = 0x400;
    const uint FileAttributeReadOnly = 0x1;
    const uint FileAttributeHidden = 0x2;
    const uint FileAttributeSystem = 0x4;
    const uint GenericRead = 0x80000000;
    const uint GenericWrite = 0x40000000;
    const uint FileShareAll = 0x7;
    const uint OpenExisting = 3;
    const uint BackupSemantics = 0x02000000;
    const uint OpenReparsePoint = 0x00200000;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? inBuffer, uint inSize,
        byte[]? outBuffer, uint outSize, out uint returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool GetDiskFreeSpaceExW(string dir, out ulong freeToCaller, out ulong total, out ulong totalFree);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern int GetDriveTypeW(string root);

    [DllImport("shell32.dll")]
    static extern bool IsUserAnAdmin();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr ShellExecuteW(IntPtr hwnd, string verb, string file, string? parameters, string? dir, int show);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetFileAttributesW(string fileName, uint attributes);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern uint GetFileAttributesW(string fileName);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern int CreateProcessW(string app, string cmdLine, IntPtr pa, IntPtr ta, bool inherit,
        uint flags, IntPtr env, string? cwd, ref StartupInfo si, out ProcessInfo pi);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo
    {
        public int cb;
        public string? reserved, desktop, title;
        public int x, y, xSize, ySize, xChars, yChars, fill, flags;
        public short show, reserved2, reserved3;
        public IntPtr reservedPtr1, reservedPtr2, reservedPtr3;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo
    {
        public IntPtr process, thread;
        public int pid, tid;
    }

    public static string Extended(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path[2..];
        return @"\\?\" + path;
    }

    public static string PlainPath(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;

    public static bool IsReparsePoint(string path)
    {
        uint attrs = GetFileAttributesW(path);
        return attrs != 0xFFFFFFFF && (attrs & FileAttributeReparsePoint) != 0;
    }

    public static string? ReparseTarget(string path)
    {
        using var handle = CreateFileW(Extended(path), GenericRead, FileShareAll, IntPtr.Zero,
            OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) return null;

        var buffer = new byte[16 * 1024];
        if (!DeviceIoControl(handle, FsctlGetReparsePoint, null, 0, buffer, (uint)buffer.Length,
                out uint returned, IntPtr.Zero))
            return null;
        if (returned < 16) return null;

        uint tag = BitConverter.ToUInt32(buffer, 0);
        if (tag != IoReparseTagMountPoint && tag != IoReparseTagSymlink) return null;

        int pathBuffer = 16;
        int substOffset = BitConverter.ToUInt16(buffer, 8);
        int substLength = BitConverter.ToUInt16(buffer, 10);
        int printOffset = BitConverter.ToUInt16(buffer, 12);
        int printLength = BitConverter.ToUInt16(buffer, 14);
        if (pathBuffer + substOffset + substLength > returned || pathBuffer + printOffset + printLength > returned)
            return null;

        string? subst = substLength > 0 ? ReadWide(buffer, pathBuffer + substOffset, substLength) : null;
        string? print = printLength > 0 ? ReadWide(buffer, pathBuffer + printOffset, printLength) : null;
        var target = !string.IsNullOrWhiteSpace(subst) ? subst : print;
        if (target is null) return null;
        if (target.StartsWith(@"\??\", StringComparison.Ordinal)) target = target[4..];
        else if (target.StartsWith(@"\\?\", StringComparison.Ordinal)) target = target[4..];
        return target.TrimEnd('\0');
    }

    static string ReadWide(byte[] buffer, int offset, int bytes) =>
        System.Text.Encoding.Unicode.GetString(buffer, offset, bytes).TrimEnd('\0');

    public static void CreateJunction(string link, string target)
    {
        if (IsReparsePoint(link)) throw new IOException($"na cestě už je reparse point: {link}");
        var canonical = Path.GetFullPath(target);
        if (!Directory.Exists(canonical)) throw new IOException($"cíl neexistuje: {canonical}");

        Directory.CreateDirectory(link);
        try
        {
            var plainLink = PlainPath(Path.GetFullPath(link));
            var data = BuildMountPointReparse(Path.GetFullPath(canonical));
            using var handle = CreateFileW(Extended(link), GenericWrite, FileShareAll, IntPtr.Zero,
                OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            // keep the relative "-->" semantics identical to the Rust implementation
            _ = plainLink;
            if (!DeviceIoControl(handle, FsctlSetReparsePoint, data, (uint)data.Length, null, 0, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch (Exception primary)
        {
            try
            {
                Directory.Delete(link, false);
            }
            catch
            {
                // ignore
            }

            if (RunMklinkJunction(link, target)) return;
            throw new IOException($"vytvoření junction selhalo: {primary.Message}", primary);
        }
    }

    static byte[] BuildMountPointReparse(string target)
    {
        var subst = System.Text.Encoding.Unicode.GetBytes(@"\??\" + target);
        var print = System.Text.Encoding.Unicode.GetBytes(target);
        int dataLength = 8 + subst.Length + 2 + print.Length + 2;
        var buffer = new byte[8 + dataLength];
        BitConverter.GetBytes(IoReparseTagMountPoint).CopyTo(buffer, 0);
        BitConverter.GetBytes((ushort)dataLength).CopyTo(buffer, 4);
        BitConverter.GetBytes((ushort)0).CopyTo(buffer, 6);
        BitConverter.GetBytes((ushort)0).CopyTo(buffer, 8);
        BitConverter.GetBytes((ushort)subst.Length).CopyTo(buffer, 10);
        BitConverter.GetBytes((ushort)(subst.Length + 2)).CopyTo(buffer, 12);
        BitConverter.GetBytes((ushort)print.Length).CopyTo(buffer, 14);
        subst.CopyTo(buffer, 16);
        print.CopyTo(buffer, 16 + subst.Length + 2);
        return buffer;
    }

    public static void RemoveJunction(string link) => Directory.Delete(link, false);

    public static void MakeWritable(string path)
    {
        uint attrs = GetFileAttributesW(Extended(path));
        if (attrs == 0xFFFFFFFF) return;
        attrs &= ~(FileAttributeReadOnly | FileAttributeHidden | FileAttributeSystem);
        SetFileAttributesW(Extended(path), attrs);
    }

    public static (ulong free, ulong total) FreeSpace(string path)
    {
        if (GetDiskFreeSpaceExW(Util.VolumeRoot(path), out ulong free, out ulong total, out _)) return (free, total);
        return (0, 0);
    }

    public static ulong AvailableSpace(string path) => FreeSpace(path).free;

    public static bool IsElevated() => IsUserAnAdmin();

    public static string LocalClock()
    {
        var now = DateTime.Now;
        return $"{now.Hour:00}:{now.Minute:00}:{now.Second:00}";
    }

    public static bool RelaunchAsAdmin()
    {
        var exe = Environment.ProcessPath ?? "";
        var result = (long)ShellExecuteW(IntPtr.Zero, "runas", exe, null, null, 1);
        return result > 32;
    }

    public static bool OpenInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer", $"\"{path}\"") { UseShellExecute = false, CreateNoWindow = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    static bool RunMklinkJunction(string link, string target)
    {
        var si = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
        var cmd = $"cmd.exe /C mklink /J \"{link}\" \"{target}\"";
        if (CreateProcessW(null!, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, null, ref si, out var pi) == 0)
            return false;
        try
        {
            using var process = Process.GetProcessById(pi.pid);
            process.WaitForExit();
            return process.ExitCode == 0 && IsReparsePoint(link);
        }
        catch
        {
            return false;
        }
    }
}
