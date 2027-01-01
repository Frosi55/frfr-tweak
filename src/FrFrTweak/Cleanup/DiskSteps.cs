using System.IO;
using System.Text.RegularExpressions;
using FrFrTweak.Core;
using FrFrTweak.Localization;

namespace FrFrTweak.Cleanup;

public sealed class FileActionStep(string path, long size, string? targetRoot) : IStep
{
    private bool IsDelete => targetRoot is null;
    private string Name => Path.GetFileName(path);

    public string Destination => targetRoot is null ? "" : Path.Combine(targetRoot, "FrFr Tweak", "Moved", RelativePart(path));

    public string Title => IsDelete ? Loc.F("files.delete.title", Name) : Loc.F("files.move.title", Name, targetRoot);
    public string WhatItDoes => IsDelete ? Loc.F("files.delete.what", path) : Loc.F("files.move.what", path, Destination);
    public string Notice => Loc.T(IsDelete ? "files.delete.notice" : "files.move.notice");
    public RiskLevel Risk => IsDelete ? RiskLevel.Medium : RiskLevel.Low;
    public string? Extra => Format.Size(size);
    public bool RequiresRestart => false;

    public Task<StepResult> RunAsync(StepContext context, CancellationToken token) => Task.Run(() =>
    {
        try
        {
            if (IsDelete)
            {
                var info = new FileInfo(path);
                if (info.IsReadOnly) info.IsReadOnly = false;
                info.Delete();
                var record = context.Session.BeginRecord("file-delete", Title, "files", false);
                record.BytesFreed = size;
                record.Notes.Add($"Deleted {path}");
                context.Session.Commit(record);
                return StepResult.Done(Loc.F("result.cleaned", Format.Size(size)), size);
            }

            FileMover.Move(path, Destination, token);
            var moved = context.Session.BeginRecord("file-move", Title, "files", true);
            moved.BytesFreed = size;
            moved.Notes.Add($"Moved {path} -> {Destination}");
            moved.UndoActions.Add(new UndoAction { Type = "MoveFile", Source = path, Destination = Destination });
            context.Session.Commit(moved);
            return StepResult.Done(Loc.F("result.moved", Destination), size);
        }
        catch (Exception ex)
        {
            context.Session.Log($"ERROR file step {path}: {ex.Message}");
            return StepResult.Failed(ex.Message);
        }
    }, token);

    private static string RelativePart(string fullPath)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (fullPath.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return Path.GetRelativePath(profile, fullPath);
        var root = Path.GetPathRoot(fullPath) ?? "";
        return fullPath[root.Length..];
    }
}

public sealed class FolderDeleteStep(string name, string path, long size) : IStep
{
    public string Title => Loc.F("cache.delete.title", name);
    public string WhatItDoes => Loc.F("cache.delete.what", path);
    public string Notice => Loc.T("cache.delete.notice");
    public RiskLevel Risk => RiskLevel.Low;
    public string? Extra => Format.Size(size);
    public bool RequiresRestart => false;

    public Task<StepResult> RunAsync(StepContext context, CancellationToken token) => Task.Run(() =>
    {
        var before = AppInfo.FreeSpace(Path.GetPathRoot(path) ?? AppInfo.SystemDrive);
        var stats = new CleanStats();
        try
        {
            FileOps.Clear(path, null, stats, token, removeRoot: true);
        }
        catch (Exception ex)
        {
            return StepResult.Failed(ex.Message);
        }

        var freed = Math.Max(0, AppInfo.FreeSpace(Path.GetPathRoot(path) ?? AppInfo.SystemDrive) - before);
        var record = context.Session.BeginRecord("cache-delete", Title, "files", false);
        record.BytesFreed = freed;
        record.Notes.Add($"Deleted {path} ({stats.Deleted} files, {stats.Skipped} skipped)");
        context.Session.Commit(record);
        var message = Loc.F("result.cleaned", Format.Size(freed));
        if (stats.Skipped > 0) message += " " + Loc.F("result.inUse", stats.Skipped);
        return StepResult.Done(message, freed);
    }, token);
}

public sealed record DevCache(string Name, string Path);

public static class DevCaches
{
    public static IEnumerable<DevCache> Find()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        DevCache[] known =
        [
            new("Hugging Face models", Path.Combine(home, @".cache\huggingface")),
            new("PyTorch hub", Path.Combine(home, @".cache\torch")),
            new("Whisper models", Path.Combine(home, @".cache\whisper")),
            new("pip cache", Path.Combine(local, @"pip\cache")),
            new("uv cache", Path.Combine(local, @"uv\cache")),
            new("npm cache", Path.Combine(local, "npm-cache")),
            new("Yarn cache", Path.Combine(local, @"Yarn\Cache")),
            new("pnpm store", Path.Combine(local, @"pnpm\store")),
            new("NuGet packages", Path.Combine(home, @".nuget\packages")),
            new("Gradle caches", Path.Combine(home, @".gradle\caches")),
            new("Cargo registry cache", Path.Combine(home, @".cargo\registry\cache")),
            new("Go build cache", Path.Combine(local, "go-build"))
        ];
        return known.Where(c => Directory.Exists(c.Path));
    }
}

public sealed record InstalledApp(string Name, string Publisher, string Location, long EstimatedBytes, string Launcher);

public static partial class InstalledApps
{
    private static readonly (string Hive, string Path)[] Roots =
    [
        ("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        ("HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Uninstall")
    ];

    public static List<InstalledApp> OnDrive(string driveRoot)
    {
        var apps = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, root) in Roots)
        {
            foreach (var id in RegistryStore.SubKeys(hive, root))
            {
                var path = $@"{root}\{id}";
                var name = RegistryStore.ReadValue(hive, path, "DisplayName") as string;
                var location = (RegistryStore.ReadValue(hive, path, "InstallLocation") as string)?.Trim().Trim('"').TrimEnd('\\');
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(location)) continue;
                if (!location.StartsWith(driveRoot, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(location)) continue;
                if (IsSystemLocation(location)) continue;
                var publisher = RegistryStore.ReadValue(hive, path, "Publisher") as string ?? "";
                var estimated = RegistryStore.ReadValue(hive, path, "EstimatedSize") is int kb ? kb * 1024L : 0;
                apps.TryAdd(location, new InstalledApp(name.Trim(), publisher.Trim(), location, estimated, Launcher(location, publisher, id)));
            }
        }

        return apps.Values.ToList();
    }

    private static bool IsSystemLocation(string location)
    {
        var trimmed = location.TrimEnd('\\');
        return trimmed.Length <= 3 ||
               string.Equals(trimmed, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);
    }

    private static string Launcher(string location, string publisher, string id)
    {
        if (location.Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase) || SteamId().IsMatch(id)) return "steam";
        if (publisher.Contains("Blizzard", StringComparison.OrdinalIgnoreCase)) return "battlenet";
        if (location.Contains("Epic Games", StringComparison.OrdinalIgnoreCase)) return "epic";
        if (publisher.Contains("Riot", StringComparison.OrdinalIgnoreCase)) return "riot";
        if (publisher.Contains("Electronic Arts", StringComparison.OrdinalIgnoreCase)) return "ea";
        if (publisher.Contains("Ubisoft", StringComparison.OrdinalIgnoreCase)) return "ubisoft";
        return "other";
    }

    [GeneratedRegex(@"^Steam App \d+$")]
    private static partial Regex SteamId();
}
