using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PMshield.App.Services;

public sealed record DriveSnapshot(string Letter, string Label, long Total, long Free);

public sealed record ComputerSnapshot(
    string Cpu,
    int LogicalCores,
    ulong TotalMemory,
    ulong FreeMemory,
    string OsName,
    string OsDetails,
    IReadOnlyList<DriveSnapshot> Drives);

/// <summary>Đọc thông tin phần cứng trực tiếp từ Windows (registry, DriveInfo, kernel32).</summary>
public static class ComputerInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    public static ComputerSnapshot Read()
    {
        string cpu = ReadCpuName();
        var (osName, osDetails) = ReadOs();

        var memory = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref memory))
        {
            memory.TotalPhys = 0;
            memory.AvailPhys = 0;
        }

        var drives = new List<DriveSnapshot>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable))
                    continue;
                string letter = drive.Name.TrimEnd('\\');
                string label = "";
                try { label = drive.VolumeLabel ?? ""; } catch { }
                drives.Add(new DriveSnapshot(letter, label, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch
            {
                // Ổ có thể rút ra giữa chừng: bỏ qua ổ đó.
            }
        }

        var ordered = drives
            .OrderBy(d => d.Letter == "C:" ? 0 : 1)
            .ThenBy(d => d.Letter, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ComputerSnapshot(
            cpu,
            Environment.ProcessorCount,
            memory.TotalPhys,
            memory.AvailPhys,
            osName,
            osDetails,
            ordered);
    }

    private static string ReadCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static (string Name, string Details) ReadOs()
    {
        string name = "Windows";
        string version = "";
        string build = Environment.OSVersion.Version.Build.ToString();
        string ubr = "";

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key is not null)
            {
                name = (key.GetValue("ProductName") as string)?.Trim() ?? name;
                version = (key.GetValue("DisplayVersion") as string)?.Trim() ?? "";
                build = (key.GetValue("CurrentBuildNumber") as string)?.Trim() ?? build;
                ubr = key.GetValue("UBR")?.ToString() ?? "";
            }
        }
        catch
        {
            // Giữ giá trị mặc định nếu không đọc được registry.
        }

        // Windows 11 vẫn ghi ProductName là "Windows 10 ..." trong registry.
        if (int.TryParse(build, out int buildNumber) && buildNumber >= 22000 &&
            name.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
        {
            name = "Windows 11" + name["Windows 10".Length..];
        }

        string buildText = string.IsNullOrEmpty(ubr) ? build : build + "." + ubr;
        string arch = Environment.Is64BitOperatingSystem ? "64 bit" : "32 bit";

        var parts = new List<string>();
        if (!string.IsNullOrEmpty(version)) parts.Add(version);
        parts.Add("Bản dựng " + buildText);
        parts.Add(arch);
        return (name, string.Join(" · ", parts));
    }
}
