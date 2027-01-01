using System.IO;
using System.Management;
using System.Security.Principal;
using FrFrTweak.Core;

namespace FrFrTweak.Services;

public sealed record GpuInfo(string Name, string Driver);

public sealed record DiskInfo(string Root, string Label, long Total, long Free, string MediaType)
{
    public long Used => Total - Free;
    public double UsedPercent => Total == 0 ? 0 : Used * 100.0 / Total;
    public bool IsLow => Total > 0 && (Free < 15L * 1024 * 1024 * 1024 || Free * 100.0 / Total < 10);
}

public sealed class SystemInfo
{
    public string Cpu { get; init; } = "";
    public int Threads { get; init; }
    public IReadOnlyList<GpuInfo> Gpus { get; init; } = [];
    public long RamBytes { get; init; }
    public string OsName { get; init; } = "";
    public int OsBuild { get; init; }
    public bool IsLaptop { get; init; }
    public bool IsAdmin { get; init; }
    public IReadOnlyList<DiskInfo> Disks { get; init; } = [];
    public string PowerPlan { get; init; } = "";

    public bool HasDedicatedGpu => Gpus.Any(g =>
        g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
        g.Name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ||
        g.Name.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
        g.Name.Contains("Arc", StringComparison.OrdinalIgnoreCase));
}

public static class SystemInfoService
{
    private static SystemInfo? current;

    public static SystemInfo Current => current ??= Collect();

    public static SystemInfo Refresh() => current = Collect();

    public static bool IsAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static SystemInfo Collect()
    {
        var build = ReadBuild();
        return new SystemInfo
        {
            Cpu = (RegistryStore.ReadValue("HKLM", @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") as string)?.Trim() ?? "",
            Threads = Environment.ProcessorCount,
            Gpus = ReadGpus(),
            RamBytes = ReadRam(),
            OsName = ReadOsName(build),
            OsBuild = build,
            IsLaptop = HasBattery(),
            IsAdmin = IsAdmin(),
            Disks = ReadDisks(),
            PowerPlan = ReadPowerPlan()
        };
    }

    private static int ReadBuild()
    {
        var text = RegistryStore.ReadValue("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber") as string;
        return int.TryParse(text, out var build) ? build : Environment.OSVersion.Version.Build;
    }

    private static string ReadOsName(int build)
    {
        const string path = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        var product = RegistryStore.ReadValue("HKLM", path, "ProductName") as string ?? "Windows";
        if (build >= 22000) product = product.Replace("Windows 10", "Windows 11");
        var display = RegistryStore.ReadValue("HKLM", path, "DisplayVersion") as string;
        return string.IsNullOrEmpty(display) ? $"{product} ({build})" : $"{product} {display} ({build})";
    }

    private static long ReadRam()
    {
        var status = new NativeMethods.MemoryStatusEx { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MemoryStatusEx>() };
        return NativeMethods.GlobalMemoryStatusEx(ref status) ? (long)status.TotalPhys : 0;
    }

    private static bool HasBattery() =>
        NativeMethods.GetSystemPowerStatus(out var status) && status.BatteryFlag != 128 && status.BatteryFlag != 255;

    private static string ReadPowerPlan()
    {
        try
        {
            return PowerApi.Name(PowerApi.GetActiveScheme());
        }
        catch
        {
            return "";
        }
    }

    private static List<GpuInfo> ReadGpus()
    {
        var list = new List<GpuInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController");
            foreach (var item in searcher.Get())
            {
                var name = item["Name"]?.ToString() ?? "";
                if (name.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase) && list.Count > 0) continue;
                list.Add(new GpuInfo(name, item["DriverVersion"]?.ToString() ?? ""));
            }
        }
        catch
        {
        }

        return list;
    }

    private static List<DiskInfo> ReadDisks()
    {
        var media = ReadMediaTypes();
        var list = new List<DiskInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                var letter = char.ToUpperInvariant(drive.Name[0]);
                list.Add(new DiskInfo(drive.Name, drive.VolumeLabel, drive.TotalSize, drive.AvailableFreeSpace,
                    media.TryGetValue(letter, out var type) ? type : "Unknown"));
            }
            catch
            {
            }
        }

        return list;
    }

    private static Dictionary<char, string> ReadMediaTypes()
    {
        var result = new Dictionary<char, string>();
        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            var types = new Dictionary<string, string>();
            using (var disks = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, MediaType FROM MSFT_PhysicalDisk")))
            {
                foreach (var disk in disks.Get())
                {
                    var id = disk["DeviceId"]?.ToString() ?? "";
                    var type = Convert.ToInt32(disk["MediaType"] ?? 0);
                    types[id] = type switch { 3 => "HDD", 4 => "SSD", _ => "Unknown" };
                }
            }

            using var partitions = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DiskNumber, DriveLetter FROM MSFT_Partition"));
            foreach (var partition in partitions.Get())
            {
                var letterValue = partition["DriveLetter"];
                if (letterValue is null) continue;
                var letter = Convert.ToChar(letterValue);
                if (letter == '\0') continue;
                var disk = partition["DiskNumber"]?.ToString() ?? "";
                if (types.TryGetValue(disk, out var type)) result[char.ToUpperInvariant(letter)] = type;
            }
        }
        catch
        {
        }

        return result;
    }
}
