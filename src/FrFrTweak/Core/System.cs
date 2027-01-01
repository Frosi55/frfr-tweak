using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace FrFrTweak.Core;

public static class AppInfo
{
    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public const string RepositoryUrl = "https://github.com/Frosi55/frfr-tweak";

    public static string DataFolder
    {
        get
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FrFr Tweak");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    public static string SystemDrive => (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\";

    public static long FreeSpace(string root)
    {
        try
        {
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return 0;
        }
    }

    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    public static void OpenUrl(string url) =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}

public static class CommandRunner
{
    public static string System32(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    public static int Run(string file, string arguments, int timeoutMs = 900_000)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.Start();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutMs))
        {
            try
            {
                process.Kill(true);
            }
            catch
            {
            }

            return -1;
        }

        Task.WaitAll(output, error);
        return process.ExitCode;
    }
}

public static class RestorePointService
{
    private const string FrequencyPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
    private const string FrequencyName = "SystemRestorePointCreationFrequency";

    public static (bool Ok, string? Error) Create(string description)
    {
        var previous = RegistryStore.Read("HKLM", FrequencyPath, FrequencyName);
        try
        {
            RegistryStore.Write("HKLM", FrequencyPath, FrequencyName, 0, RegistryValueKind.DWord);
            var scope = new ManagementScope(@"\\.\root\default");
            scope.Connect();
            using var restore = new ManagementClass(scope, new ManagementPath("SystemRestore"), null);
            try
            {
                restore.InvokeMethod("Enable", [AppInfo.SystemDrive]);
            }
            catch
            {
            }

            var result = restore.InvokeMethod("CreateRestorePoint", [description, 12u, 100u]);
            var code = Convert.ToUInt32(result);
            return code == 0 ? (true, null) : (false, $"System Restore error code {code}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            try
            {
                RegistryStore.Restore(previous);
            }
            catch
            {
            }
        }
    }

    public static void OpenSystemRestore() =>
        Process.Start(new ProcessStartInfo(CommandRunner.System32("rstrui.exe")) { UseShellExecute = true });
}

public static class UndoService
{
    public static List<string> Undo(BackupSession session, ChangeRecord record)
    {
        var errors = new List<string>();
        foreach (var snapshot in Enumerable.Reverse(record.Registry))
        {
            try
            {
                RegistryStore.Restore(snapshot);
                session.Log($"UNDO {snapshot.Hive}\\{snapshot.Path} [{snapshot.Name}] existed={snapshot.Existed}");
            }
            catch (Exception ex)
            {
                errors.Add($"{snapshot.Path}\\{snapshot.Name}: {ex.Message}");
            }
        }

        foreach (var action in Enumerable.Reverse(record.UndoActions))
        {
            try
            {
                Execute(action);
                session.Log($"UNDO action {action.Type}");
            }
            catch (Exception ex)
            {
                errors.Add($"{action.Type}: {ex.Message}");
            }
        }

        record.Undone = true;
        session.Save();
        session.Log($"Undone '{record.Id}' with {errors.Count} error(s)");
        return errors;
    }

    private static void Execute(UndoAction action)
    {
        switch (action.Type)
        {
            case "Command":
                CommandRunner.Run(action.File!, action.Arguments ?? "", 120_000);
                break;
            case "PowerValue":
                PowerApi.WriteAc(Guid.Parse(action.Scheme!), Guid.Parse(action.Subgroup!), Guid.Parse(action.Setting!), action.Value);
                var active = PowerApi.GetActiveScheme();
                PowerApi.SetActiveScheme(active);
                break;
            case "ActiveScheme":
                PowerApi.SetActiveScheme(Guid.Parse(action.Scheme!));
                break;
            case "MoveFile":
                FileMover.Move(action.Destination!, action.Source!, CancellationToken.None);
                break;
        }
    }
}

public static class PowerApi
{
    public static readonly Guid UltimateTemplate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    public static Guid GetActiveScheme()
    {
        var result = NativeMethods.PowerGetActiveScheme(IntPtr.Zero, out var pointer);
        if (result != 0) throw new Win32Exception((int)result);
        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            NativeMethods.LocalFree(pointer);
        }
    }

    public static void SetActiveScheme(Guid scheme)
    {
        var result = NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref scheme);
        if (result != 0) throw new Win32Exception((int)result);
    }

    public static uint? ReadAc(Guid scheme, Guid subgroup, Guid setting)
    {
        var result = NativeMethods.PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref subgroup, ref setting, out var value);
        return result == 0 ? value : null;
    }

    public static void WriteAc(Guid scheme, Guid subgroup, Guid setting, uint value)
    {
        var result = NativeMethods.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subgroup, ref setting, value);
        if (result != 0) throw new Win32Exception((int)result);
    }

    public static List<Guid> Schemes()
    {
        var list = new List<Guid>();
        uint index = 0;
        var buffer = new byte[16];
        var size = 16u;
        while (NativeMethods.PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, index, buffer, ref size) == 0)
        {
            list.Add(new Guid(buffer));
            index++;
            size = 16;
        }

        return list;
    }

    public static string Name(Guid scheme)
    {
        uint size = 0;
        NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, null, ref size);
        if (size == 0) return "";
        var buffer = new byte[size];
        if (NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref size) != 0) return "";
        return Encoding.Unicode.GetString(buffer).TrimEnd('\0');
    }

    public static Guid Duplicate(Guid source)
    {
        var destination = IntPtr.Zero;
        var result = NativeMethods.PowerDuplicateScheme(IntPtr.Zero, ref source, ref destination);
        if (result != 0) throw new Win32Exception((int)result);
        try
        {
            return Marshal.PtrToStructure<Guid>(destination);
        }
        finally
        {
            NativeMethods.LocalFree(destination);
        }
    }
}

internal static class NativeMethods
{
    public const uint SpiSetMouse = 0x0004;
    public const uint SpifUpdateAndBroadcast = 0x03;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SystemParametersInfo(uint action, uint param, int[] value, uint winIni);

    [DllImport("powrprof.dll")]
    public static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

    [DllImport("powrprof.dll")]
    public static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);

    [DllImport("powrprof.dll")]
    public static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);

    [DllImport("powrprof.dll")]
    public static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, uint value);

    [DllImport("powrprof.dll")]
    public static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr subgroup, uint access, uint index, byte[] buffer, ref uint size);

    [DllImport("powrprof.dll")]
    public static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr subgroup, IntPtr setting, byte[]? buffer, ref uint size);

    [DllImport("powrprof.dll")]
    public static extern uint PowerDuplicateScheme(IntPtr root, ref Guid source, ref IntPtr destination);

    [DllImport("kernel32.dll")]
    public static extern IntPtr LocalFree(IntPtr memory);

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatusEx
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
    public static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    public static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [StructLayout(LayoutKind.Sequential)]
    public struct RecycleBinInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHQueryRecycleBin(string? root, ref RecycleBinInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHEmptyRecycleBin(IntPtr window, string? root, uint flags);

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
