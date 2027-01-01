using System.Diagnostics;
using System.IO;
using FrFrTweak.Core;
using FrFrTweak.Localization;

namespace FrFrTweak.Cleanup;

public abstract class CleanupTask : IStep
{
    public abstract string Id { get; }
    public abstract RiskLevel Risk { get; }
    public string Title => Loc.T($"clean.{Id}.title");
    public string WhatItDoes => Loc.T($"clean.{Id}.what");
    public string Notice => Loc.T($"clean.{Id}.notice");
    public long? MeasuredBytes { get; set; }
    public bool RequiresRestart => false;
    public virtual bool SizeIsKnown => true;

    public string? Extra =>
        !SizeIsKnown ? Loc.T("clean.sizeUnknown") :
        MeasuredBytes is long bytes ? Loc.F("common.about", Format.Size(bytes)) : null;

    protected virtual string[] Processes => [];
    protected virtual string AppName => "";

    public abstract long Measure(CancellationToken token);

    protected abstract void Clean(CleanStats stats, CancellationToken token);

    public Task<StepResult> RunAsync(StepContext context, CancellationToken token) => Task.Run(() =>
    {
        var running = Processes.SelectMany(Process.GetProcessesByName).ToList();
        if (running.Count > 0)
        {
            if (!context.Ask(Loc.T("clean.running.title"), Loc.F("clean.running.message", AppName)))
                return StepResult.Skipped(Loc.T("result.skippedRunning"));
            CloseAll(running);
        }

        var drive = AppInfo.SystemDrive;
        var before = AppInfo.FreeSpace(drive);
        var stats = new CleanStats();
        try
        {
            Clean(stats, token);
        }
        catch (OperationCanceledException)
        {
            return StepResult.Skipped(Loc.T("result.cancelled"));
        }
        catch (Exception ex)
        {
            context.Session.Log($"ERROR cleanup {Id}: {ex.Message}");
            return StepResult.Failed(ex.Message);
        }

        var freed = Math.Max(0, AppInfo.FreeSpace(drive) - before);
        var record = context.Session.BeginRecord(Id, Title, "cleanup", false);
        record.BytesFreed = freed;
        record.Notes.Add($"Deleted {stats.Deleted} item(s), skipped {stats.Skipped} in use");
        context.Session.Commit(record);
        MeasuredBytes = null;
        var message = Loc.F("result.cleaned", Format.Size(freed));
        if (stats.Skipped > 0) message += " " + Loc.F("result.inUse", stats.Skipped);
        return StepResult.Done(message, freed);
    }, token);

    private static void CloseAll(List<Process> processes)
    {
        foreach (var process in processes)
        {
            try
            {
                process.CloseMainWindow();
            }
            catch
            {
            }
        }

        foreach (var process in processes)
        {
            try
            {
                if (!process.WaitForExit(5000)) process.Kill(true);
            }
            catch
            {
            }
        }
    }
}

public class FolderCleanupTask(
    string id,
    RiskLevel risk,
    Func<IEnumerable<string>> paths,
    TimeSpan? minimumAge = null,
    string[]? processes = null,
    string appName = "") : CleanupTask
{
    public override string Id => id;
    public override RiskLevel Risk => risk;
    protected override string[] Processes => processes ?? [];
    protected override string AppName => appName;

    private DateTime? Cutoff => minimumAge is { } age ? DateTime.Now - age : null;

    public override long Measure(CancellationToken token) =>
        paths().Distinct(StringComparer.OrdinalIgnoreCase).Sum(p => FileOps.Size(p, Cutoff, token));

    protected override void Clean(CleanStats stats, CancellationToken token)
    {
        foreach (var path in paths().Distinct(StringComparer.OrdinalIgnoreCase)) FileOps.Clear(path, Cutoff, stats, token);
    }
}

public sealed class UpdateCacheTask : FolderCleanupTask
{
    private static readonly string[] Services = ["wuauserv", "bits", "dosvc"];

    public UpdateCacheTask()
        : base("update-cache", RiskLevel.Safe, () => [Path.Combine(Win, "SoftwareDistribution", "Download")])
    {
    }

    private static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    protected override void Clean(CleanStats stats, CancellationToken token)
    {
        var net = CommandRunner.System32("net.exe");
        foreach (var service in Services) CommandRunner.Run(net, $"stop {service} /y", 120_000);
        try
        {
            base.Clean(stats, token);
        }
        finally
        {
            foreach (var service in Services) CommandRunner.Run(net, $"start {service}", 120_000);
        }
    }
}

public sealed class DeliveryOptimizationTask : FolderCleanupTask
{
    public DeliveryOptimizationTask()
        : base("delivery", RiskLevel.Safe, () =>
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")
        ])
    {
    }

    protected override void Clean(CleanStats stats, CancellationToken token)
    {
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var code = CommandRunner.Run(powershell, "-NoProfile -NonInteractive -Command \"Delete-DeliveryOptimizationCache -Force\"", 300_000);
        if (code != 0) base.Clean(stats, token);
    }
}

public sealed class RecycleBinTask : CleanupTask
{
    public override string Id => "recycle-bin";
    public override RiskLevel Risk => RiskLevel.Low;

    public override long Measure(CancellationToken token)
    {
        var info = new NativeMethods.RecycleBinInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RecycleBinInfo>() };
        return NativeMethods.SHQueryRecycleBin(null, ref info) == 0 ? info.Bytes : 0;
    }

    protected override void Clean(CleanStats stats, CancellationToken token)
    {
        NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null, 0x7);
        stats.Deleted++;
    }
}

public sealed class ComponentStoreTask : CleanupTask
{
    public override string Id => "component-store";
    public override RiskLevel Risk => RiskLevel.Safe;
    public override bool SizeIsKnown => false;

    public override long Measure(CancellationToken token) => 0;

    protected override void Clean(CleanStats stats, CancellationToken token)
    {
        CommandRunner.Run(CommandRunner.System32("Dism.exe"), "/Online /Cleanup-Image /StartComponentCleanup /Quiet", 3_600_000);
        stats.Deleted++;
    }
}

public static class CleanupCatalog
{
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    public static IReadOnlyList<CleanupTask> Create() =>
    [
        new FolderCleanupTask("user-temp", RiskLevel.Safe, () => [Path.GetTempPath()], TimeSpan.FromDays(1)),
        new FolderCleanupTask("windows-temp", RiskLevel.Safe, () => [Path.Combine(Win, "Temp")], TimeSpan.FromDays(1)),
        new UpdateCacheTask(),
        new DeliveryOptimizationTask(),
        new FolderCleanupTask("error-reports", RiskLevel.Safe, () =>
        [
            Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportArchive"),
            Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportQueue"),
            Path.Combine(Local, "CrashDumps"),
            Path.Combine(Win, "Minidump"),
            Path.Combine(Win, "MEMORY.DMP")
        ]),
        new RecycleBinTask(),
        new FolderCleanupTask("shader-cache", RiskLevel.Low, () =>
        [
            Path.Combine(Local, @"NVIDIA\DXCache"),
            Path.Combine(Local, @"NVIDIA\GLCache"),
            Path.Combine(Local, @"AMD\DxCache"),
            Path.Combine(Local, @"AMD\DxcCache"),
            Path.Combine(Local, @"AMD\GLCache"),
            Path.Combine(Local, @"Intel\ShaderCache"),
            Path.Combine(Local, "D3DSCache")
        ]),
        new FolderCleanupTask("roblox", RiskLevel.Low, () =>
        [
            Path.Combine(Local, @"Roblox\rbx-storage"),
            Path.Combine(Local, @"Roblox\tmp-capture-storage"),
            Path.Combine(Local, @"Roblox\Downloads"),
            Path.Combine(Local, @"Roblox\logs")
        ], null, ["RobloxPlayerBeta", "RobloxStudioBeta"], "Roblox"),
        new FolderCleanupTask("browser", RiskLevel.Low, BrowserCaches, null, ["chrome", "msedge", "brave", "firefox"], "Chrome / Edge / Brave / Firefox"),
        new ComponentStoreTask()
    ];

    private static IEnumerable<string> BrowserCaches()
    {
        string[] chromium =
        [
            Path.Combine(Local, @"Google\Chrome\User Data"),
            Path.Combine(Local, @"Microsoft\Edge\User Data"),
            Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data")
        ];
        foreach (var root in chromium.Where(Directory.Exists))
        {
            foreach (var profile in SafeDirectories(root))
            {
                var name = Path.GetFileName(profile);
                if (name != "Default" && !name.StartsWith("Profile ", StringComparison.Ordinal) && name != "Guest Profile") continue;
                yield return Path.Combine(profile, "Cache");
                yield return Path.Combine(profile, "Code Cache");
                yield return Path.Combine(profile, "GPUCache");
                yield return Path.Combine(profile, @"Service Worker\CacheStorage");
            }
        }

        var firefox = Path.Combine(Local, @"Mozilla\Firefox\Profiles");
        foreach (var profile in SafeDirectories(firefox)) yield return Path.Combine(profile, "cache2");
    }

    private static IEnumerable<string> SafeDirectories(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.GetDirectories(path) : [];
        }
        catch
        {
            return [];
        }
    }
}
