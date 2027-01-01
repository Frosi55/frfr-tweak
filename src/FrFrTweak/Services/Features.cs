using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using FrFrTweak.Cleanup;
using FrFrTweak.Core;

namespace FrFrTweak.Services;

public static class LiveStats
{
    private static long lastIdle;
    private static long lastTotal;

    public static double CpuPercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        var total = kernel + user;
        var idleDelta = idle - lastIdle;
        var totalDelta = total - lastTotal;
        var first = lastTotal == 0;
        lastIdle = idle;
        lastTotal = total;
        if (first || totalDelta <= 0) return 0;
        return Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
    }

    public static (long Used, long Total, double Percent) Memory()
    {
        var status = new NativeMethods.MemoryStatusEx { Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatusEx>() };
        if (!NativeMethods.GlobalMemoryStatusEx(ref status)) return (0, 0, 0);
        var total = (long)status.TotalPhys;
        var used = total - (long)status.AvailPhys;
        return (used, total, status.MemoryLoad);
    }

    public static int ProcessCount()
    {
        try
        {
            return Process.GetProcesses().Length;
        }
        catch
        {
            return 0;
        }
    }

    public static int RunningServices()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Service WHERE State = 'Running'");
            return searcher.Get().Count;
        }
        catch
        {
            return 0;
        }
    }

    public static TimeSpan Uptime() => TimeSpan.FromMilliseconds(Environment.TickCount64);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}

public sealed class PerformanceSnapshot
{
    public DateTime TakenAt { get; set; }
    public double IdleCpu { get; set; }
    public long RamUsed { get; set; }
    public int Processes { get; set; }
    public int Services { get; set; }
    public double Ping { get; set; }

    public static async Task<PerformanceSnapshot> TakeAsync()
    {
        var ping = NetworkTests.PingAsync("1.1.1.1", 10, 100);
        var cpu = await Task.Run(() =>
        {
            LiveStats.CpuPercent();
            var samples = new List<double>();
            for (var i = 0; i < 6; i++)
            {
                Thread.Sleep(500);
                samples.Add(LiveStats.CpuPercent());
            }

            return samples.Average();
        });
        var snapshot = await Task.Run(() => new PerformanceSnapshot
        {
            TakenAt = DateTime.Now,
            IdleCpu = Math.Round(cpu, 1),
            RamUsed = LiveStats.Memory().Used,
            Processes = LiveStats.ProcessCount(),
            Services = LiveStats.RunningServices()
        });
        var result = await ping;
        snapshot.Ping = result.Received > 0 ? Math.Round(result.Average, 1) : -1;
        return snapshot;
    }

    public static PerformanceSnapshot? LoadBaseline()
    {
        try
        {
            var json = SettingsService.Current.BaselineJson;
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<PerformanceSnapshot>(json);
        }
        catch
        {
            return null;
        }
    }

    public void SaveAsBaseline()
    {
        SettingsService.Current.BaselineJson = JsonSerializer.Serialize(this);
        SettingsService.Save();
    }
}

public sealed record DetectedGame(string Name, string ExePath, string Source);

public static class GameDetector
{
    private static readonly string[] LauncherNames =
        ["steam", "battle.net", "epic games launcher", "riot client", "ea app", "origin", "ubisoft connect", "uplay"];

    private static readonly string[] SkipExe =
        ["launcher", "crash", "setup", "unins", "redist", "helper", "report", "updater", "install", "vc_", "dxsetup", "ue4prereq", "easyanticheat", "battleye", "cefprocess", "webhelper"];

    public static List<DetectedGame> Detect()
    {
        var games = new List<DetectedGame>();
        var roblox = FindRoblox();
        if (roblox is not null) games.Add(new DetectedGame("Roblox", roblox, "Roblox"));

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            List<InstalledApp> apps;
            try
            {
                apps = InstalledApps.OnDrive(drive.RootDirectory.FullName);
            }
            catch
            {
                continue;
            }

            foreach (var app in apps.Where(a => a.Launcher != "other"))
            {
                if (LauncherNames.Any(n => app.Name.Contains(n, StringComparison.OrdinalIgnoreCase))) continue;
                var exe = FindMainExe(app.Location);
                if (exe is not null) games.Add(new DetectedGame(app.Name, exe, LauncherLabel(app.Launcher)));
            }
        }

        foreach (var custom in SettingsService.Current.CustomGames.Where(File.Exists))
        {
            games.Add(new DetectedGame(Path.GetFileNameWithoutExtension(custom), custom, "custom"));
        }

        return games
            .GroupBy(g => g.ExePath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static string LauncherLabel(string launcher) => launcher switch
    {
        "steam" => "Steam",
        "battlenet" => "Battle.net",
        "epic" => "Epic",
        "riot" => "Riot",
        "ea" => "EA",
        "ubisoft" => "Ubisoft",
        _ => ""
    };

    private static string? FindRoblox()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string[] roots =
        [
            Path.Combine(local, "Roblox", "Versions"),
            Path.Combine(x86, "Roblox", "Versions"),
            Path.Combine(local, "Bloxstrap", "Versions"),
            Path.Combine(local, "Fishstrap", "Versions")
        ];
        return roots
            .Where(Directory.Exists)
            .SelectMany(r => SafeFiles(r, "RobloxPlayerBeta.exe", SearchOption.AllDirectories))
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault()?.FullName;
    }

    private static string? FindMainExe(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        var folderName = Path.GetFileName(folder.TrimEnd('\\'));
        var candidates = SafeFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
            .Concat(SafeDirectories(folder).SelectMany(d => SafeFiles(d, "*.exe", SearchOption.TopDirectoryOnly)))
            .Where(f => !SkipExe.Any(s => Path.GetFileName(f).Contains(s, StringComparison.OrdinalIgnoreCase)))
            .Select(f => new FileInfo(f))
            .ToList();
        if (candidates.Count == 0) return null;
        var simple = Simplify(folderName);
        var named = candidates.FirstOrDefault(f => Simplify(Path.GetFileNameWithoutExtension(f.Name)) == simple);
        return (named ?? candidates.OrderByDescending(f => f.Length).First()).FullName;
    }

    private static string Simplify(string text) => Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]", "");

    private static IEnumerable<string> SafeFiles(string folder, string pattern, SearchOption option)
    {
        try
        {
            return Directory.EnumerateFiles(folder, pattern, new System.IO.EnumerationOptions
            {
                RecurseSubdirectories = option == SearchOption.AllDirectories,
                IgnoreInaccessible = true,
                MaxRecursionDepth = 2
            }).ToList();
        }
        catch
        {
            return [];
        }
    }

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder).ToList();
        }
        catch
        {
            return [];
        }
    }
}

public sealed record RunningApp(string ProcessName, string Title, string? Path);

public static class GameModeService
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "csrss", "winlogon", "svchost", "ApplicationFrameHost", "TextInputHost", "SystemSettings",
        "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "LockApp", "sihost", "ctfmon", "FrFr-Tweak"
    };

    private static readonly List<string> Closed = [];

    public static bool IsActive { get; private set; }

    public static IReadOnlyList<string> ClosedApps => Closed;

    public static List<RunningApp> RunningWindowApps()
    {
        var session = Process.GetCurrentProcess().SessionId;
        var list = new List<RunningApp>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.SessionId != session || process.MainWindowHandle == IntPtr.Zero) continue;
                if (Protected.Contains(process.ProcessName)) continue;
                list.Add(new RunningApp(process.ProcessName, process.MainWindowTitle, TryPath(process)));
            }
            catch
            {
            }
            finally
            {
                process.Dispose();
            }
        }

        return list.GroupBy(a => a.ProcessName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(a => a.ProcessName).ToList();
    }

    public static List<string> RunningFromList(IEnumerable<string> names)
    {
        var set = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Process.GetProcesses()
            .Select(p =>
            {
                using (p) return p.ProcessName;
            })
            .Where(set.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static async Task<int> StartAsync(IEnumerable<string> names)
    {
        var set = names.Where(n => !Protected.Contains(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Closed.Clear();
        var count = 0;
        await Task.Run(() =>
        {
            var targets = Process.GetProcesses().Where(p => set.Contains(p.ProcessName)).ToList();
            foreach (var process in targets)
            {
                var path = TryPath(process);
                if (path is not null && !Closed.Contains(path, StringComparer.OrdinalIgnoreCase) && process.MainWindowHandle != IntPtr.Zero) Closed.Add(path);
                try
                {
                    process.CloseMainWindow();
                }
                catch
                {
                }
            }

            var deadline = DateTime.UtcNow.AddSeconds(5);
            foreach (var process in targets)
            {
                try
                {
                    var left = deadline - DateTime.UtcNow;
                    if (!process.WaitForExit(left > TimeSpan.Zero ? left : TimeSpan.Zero)) process.Kill(true);
                    count++;
                }
                catch
                {
                }
                finally
                {
                    process.Dispose();
                }
            }
        });
        IsActive = true;
        return count;
    }

    public static int Stop()
    {
        var started = 0;
        foreach (var path in Closed.Where(File.Exists))
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                started++;
            }
            catch
            {
            }
        }

        Closed.Clear();
        IsActive = false;
        return started;
    }

    private static string? TryPath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }
}

public static class UpdateService
{
    public static async Task<(Version? Latest, string? Url)> LatestAsync()
    {
        var match = Regex.Match(AppInfo.RepositoryUrl, @"github\.com/([^/]+)/([^/]+)");
        if (!match.Success || match.Groups[1].Value == "OWNER") return (null, null);
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FrFr-Tweak");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        var json = await client.GetStringAsync($"https://api.github.com/repos/{match.Groups[1].Value}/{match.Groups[2].Value}/releases/latest");
        using var document = JsonDocument.Parse(json);
        var tag = document.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
        var url = document.RootElement.GetProperty("html_url").GetString();
        return Version.TryParse(tag, out var version) ? (version, url) : (null, url);
    }

    public static bool IsConfigured => !AppInfo.RepositoryUrl.Contains("/OWNER/", StringComparison.Ordinal);

    public static Version Current => Version.TryParse(AppInfo.Version, out var version) ? version : new Version(0, 0, 0);
}

public sealed class SettingsExport
{
    public string App { get; set; } = "FrFr Tweak";
    public string Version { get; set; } = AppInfo.Version;
    public DateTime ExportedAt { get; set; } = DateTime.Now;
    public List<string> Tweaks { get; set; } = [];
    public List<string> GameModeApps { get; set; } = [];
    public List<string> CustomGames { get; set; } = [];
    public string? Theme { get; set; }
    public string? Language { get; set; }
    public bool CreateRestorePoint { get; set; } = true;
}
