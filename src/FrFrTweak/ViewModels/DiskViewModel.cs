using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Input;
using FrFrTweak.Cleanup;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.ViewModels;

public sealed class FolderEntry(string name, string path, bool isFile) : ObservableObject
{
    private long size;
    private bool measuring = !isFile;
    private double percent;

    public string Name => name;
    public string Path => path;
    public bool IsFile => isFile;
    public string Glyph => isFile ? "" : "";

    public long Size
    {
        get => size;
        set
        {
            if (Set(ref size, value)) OnPropertyChanged(nameof(SizeText));
        }
    }

    public bool Measuring
    {
        get => measuring;
        set
        {
            if (Set(ref measuring, value)) OnPropertyChanged(nameof(SizeText));
        }
    }

    public double Percent
    {
        get => percent;
        set => Set(ref percent, value);
    }

    public string SizeText => measuring ? Loc.T("clean.measuring") : Format.Size(size);
}

public sealed class FileEntry(FileInfo file, string? tag) : ObservableObject
{
    private bool isSelected;

    public string Name => file.Name;
    public string Path => file.FullName;
    public long Size => file.Length;
    public string SizeText => Format.Size(file.Length);
    public string DateText => Format.Date(file.LastWriteTime);
    public string? Tag => tag is null ? null : Loc.T(tag);
    public Action? SelectionChanged { get; set; }

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (Set(ref isSelected, value)) SelectionChanged?.Invoke();
        }
    }
}

public sealed class TargetDrive(DiskInfo disk) : ObservableObject
{
    private bool isSelected;
    public string Root => disk.Root;
    public string Text => $"{disk.Root.TrimEnd('\\')}  ·  {Loc.F("disk.freeOn", Format.Size(disk.Free))}";

    public bool IsSelected
    {
        get => isSelected;
        set => Set(ref isSelected, value);
    }
}

public sealed class AppEntry(InstalledApp app) : ObservableObject
{
    private long size = app.EstimatedBytes;
    private bool measuring = app.EstimatedBytes == 0;

    public string Name => app.Name;
    public string Publisher => app.Publisher;
    public string Location => app.Location;
    public string Tip => Loc.T($"apps.tip.{app.Launcher}");
    public ICommand OpenCommand => new RelayCommand(() => AppInfo.OpenFolder(app.Location));

    public long Size
    {
        get => size;
        set
        {
            if (Set(ref size, value)) OnPropertyChanged(nameof(SizeText));
        }
    }

    public bool Measuring
    {
        get => measuring;
        set
        {
            if (Set(ref measuring, value)) OnPropertyChanged(nameof(SizeText));
        }
    }

    public string SizeText => measuring ? Loc.T("clean.measuring") : Format.Size(size);
}

public sealed class CacheEntry(DevCache cache) : ObservableObject
{
    private long size;
    private bool measuring = true;
    private bool isSelected;

    public string Name => cache.Name;
    public string Path => cache.Path;
    public Action? SelectionChanged { get; set; }
    public ICommand OpenCommand => new RelayCommand(() => AppInfo.OpenFolder(cache.Path));

    public long Size
    {
        get => size;
        set
        {
            if (Set(ref size, value)) OnPropertyChanged(nameof(SizeText));
        }
    }

    public bool Measuring
    {
        get => measuring;
        set
        {
            if (Set(ref measuring, value)) OnPropertyChanged(nameof(SizeText));
        }
    }

    public string SizeText => measuring ? Loc.T("clean.measuring") : Format.Size(size);

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (Set(ref isSelected, value)) SelectionChanged?.Invoke();
        }
    }
}

public sealed partial class DiskViewModel : ObservableObject, IPage
{
    private const long MinimumFileSize = 20L * 1024 * 1024;
    private const long MinimumAppSize = 1L * 1024 * 1024 * 1024;
    private readonly HashSet<string> loadedTabs = [];
    private string tab = "explorer";
    private string currentPath = AppInfo.SystemDrive;
    private bool busy;
    private CancellationTokenSource? explorerCancellation;

    public DiskViewModel()
    {
        OpenEntryCommand = new RelayCommand(p =>
        {
            if (p is FolderEntry { IsFile: false } entry) _ = Browse(entry.Path);
        });
        UpCommand = new RelayCommand(() =>
        {
            var parent = Directory.GetParent(currentPath.TrimEnd('\\'));
            if (parent is not null) _ = Browse(parent.FullName);
            else if (currentPath.TrimEnd('\\').Length > 2) _ = Browse(System.IO.Path.GetPathRoot(currentPath)!);
        }, () => currentPath.TrimEnd('\\').Length > 2);
        RescanCommand = new RelayCommand(() => _ = Browse(currentPath));
        OpenInExplorerCommand = new RelayCommand(() => AppInfo.OpenFolder(currentPath));
        DeleteFilesCommand = new RelayCommand(DeleteFiles, () => Files.Any(f => f.IsSelected));
        MoveFilesCommand = new RelayCommand(MoveFiles, () => Files.Any(f => f.IsSelected) && Targets.Any(t => t.IsSelected));
        DeleteCachesCommand = new RelayCommand(DeleteCaches, () => Caches.Any(c => c.IsSelected));
        ReloadTabCommand = new RelayCommand(() =>
        {
            loadedTabs.Remove(tab);
            LoadTab();
        });
        Loc.Instance.LanguageChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    public ObservableCollection<FolderEntry> Entries { get; } = [];
    public ObservableCollection<FileEntry> Files { get; } = [];
    public ObservableCollection<TargetDrive> Targets { get; } = [];
    public ObservableCollection<AppEntry> Apps { get; } = [];
    public ObservableCollection<CacheEntry> Caches { get; } = [];
    public ICommand OpenEntryCommand { get; }
    public ICommand UpCommand { get; }
    public ICommand RescanCommand { get; }
    public ICommand OpenInExplorerCommand { get; }
    public ICommand DeleteFilesCommand { get; }
    public ICommand MoveFilesCommand { get; }
    public ICommand DeleteCachesCommand { get; }
    public ICommand ReloadTabCommand { get; }

    public string Tab
    {
        get => tab;
        set
        {
            if (Set(ref tab, value)) LoadTab();
        }
    }

    public string CurrentPath
    {
        get => currentPath;
        private set => Set(ref currentPath, value);
    }

    public bool Busy
    {
        get => busy;
        private set => Set(ref busy, value);
    }

    public string FilesSelectedText
    {
        get
        {
            var selected = Files.Where(f => f.IsSelected).ToList();
            return Loc.F("clean.selected", selected.Count, Format.Size(selected.Sum(f => f.Size)));
        }
    }

    public string CachesSelectedText
    {
        get
        {
            var selected = Caches.Where(c => c.IsSelected).ToList();
            return Loc.F("clean.selected", selected.Count, Format.Size(selected.Sum(c => c.Size)));
        }
    }

    public bool HasTargets => Targets.Count > 0;

    public void Activate() => LoadTab();

    private void LoadTab()
    {
        if (!loadedTabs.Add(tab)) return;
        switch (tab)
        {
            case "explorer":
                _ = Browse(currentPath);
                break;
            case "downloads":
                _ = LoadDownloads();
                break;
            case "apps":
                _ = LoadApps();
                break;
            case "caches":
                _ = LoadCaches();
                break;
        }
    }

    private async Task Browse(string path)
    {
        explorerCancellation?.Cancel();
        var cancellation = explorerCancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        CurrentPath = path;
        Entries.Clear();
        Busy = true;
        try
        {
            var (directories, files) = await Task.Run(() => ListChildren(path));
            foreach (var file in files) Entries.Add(new FolderEntry(file.Name, file.FullName, true) { Size = file.Length, Measuring = false });
            var folderEntries = directories.Select(d => new FolderEntry(d.Name, d.FullName, false)).ToList();
            foreach (var entry in folderEntries) Entries.Add(entry);
            using var gate = new SemaphoreSlim(4);
            await Task.WhenAll(folderEntries.Select(async entry =>
            {
                await gate.WaitAsync(token);
                try
                {
                    entry.Size = await Task.Run(() => FileOps.Size(entry.Path, null, token), token);
                }
                finally
                {
                    gate.Release();
                }

                entry.Measuring = false;
                UpdatePercents();
            }));
            var sorted = Entries.OrderByDescending(e => e.Size).ToList();
            Entries.Clear();
            foreach (var entry in sorted) Entries.Add(entry);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!token.IsCancellationRequested) Busy = false;
        }
    }

    private static (List<DirectoryInfo>, List<FileInfo>) ListChildren(string path)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
        var root = new DirectoryInfo(path);
        var directories = root.EnumerateDirectories("*", options)
            .Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .ToList();
        var files = root.EnumerateFiles("*", options).Where(f => f.Length >= MinimumFileSize).ToList();
        return (directories, files);
    }

    private void UpdatePercents()
    {
        var total = Entries.Sum(e => e.Size);
        foreach (var entry in Entries) entry.Percent = total == 0 ? 0 : entry.Size * 100.0 / total;
    }

    private async Task LoadDownloads()
    {
        Busy = true;
        Files.Clear();
        Targets.Clear();
        try
        {
            var folder = DownloadsFolder();
            var list = await Task.Run(() => FileOps.Files(folder, true)
                .Where(f => f.Length >= MinimumFileSize)
                .OrderByDescending(f => f.Length)
                .ToList());
            foreach (var file in list)
            {
                Files.Add(new FileEntry(file, DriverInstaller().IsMatch(file.Name) ? "downloads.tag.driver" :
                    file.Extension.Equals(".iso", StringComparison.OrdinalIgnoreCase) || IsInstaller(file) ? "downloads.tag.installer" : null)
                {
                    SelectionChanged = OnFilesChanged
                });
            }

            var info = await Task.Run(SystemInfoService.Refresh);
            foreach (var disk in info.Disks.Where(d => !string.Equals(d.Root, System.IO.Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase)))
                Targets.Add(new TargetDrive(disk));
            if (Targets.Count > 0) Targets.OrderByDescending(t => t.Root).Last().IsSelected = true;
            OnPropertyChanged(nameof(HasTargets));
            OnFilesChanged();
        }
        finally
        {
            Busy = false;
        }
    }

    private static bool IsInstaller(FileInfo file) =>
        file.Extension.ToLowerInvariant() is ".exe" or ".msi" or ".msix";

    private static string DownloadsFolder()
    {
        var value = RegistryStore.ReadValue("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders", "{374DE290-123F-4565-9164-39C4925E467B}") as string;
        return !string.IsNullOrEmpty(value) && Directory.Exists(value)
            ? value
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    private async Task LoadApps()
    {
        Busy = true;
        Apps.Clear();
        try
        {
            var apps = await Task.Run(() => InstalledApps.OnDrive(AppInfo.SystemDrive));
            var entries = apps.Select(a => new AppEntry(a)).ToList();
            using var gate = new SemaphoreSlim(3);
            await Task.WhenAll(entries.Where(e => e.Measuring).Select(async entry =>
            {
                await gate.WaitAsync();
                try
                {
                    entry.Size = await Task.Run(() => FileOps.Size(entry.Location));
                }
                finally
                {
                    gate.Release();
                    entry.Measuring = false;
                }
            }));
            foreach (var entry in entries.Where(e => e.Size >= MinimumAppSize).OrderByDescending(e => e.Size)) Apps.Add(entry);
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task LoadCaches()
    {
        Busy = true;
        Caches.Clear();
        try
        {
            var found = await Task.Run(() => DevCaches.Find().ToList());
            foreach (var cache in found) Caches.Add(new CacheEntry(cache) { SelectionChanged = OnCachesChanged });
            await Task.WhenAll(Caches.Select(async entry =>
            {
                entry.Size = await Task.Run(() => FileOps.Size(entry.Path));
                entry.Measuring = false;
            }));
            var sorted = Caches.Where(c => c.Size > 0).OrderByDescending(c => c.Size).ToList();
            Caches.Clear();
            foreach (var entry in sorted) Caches.Add(entry);
            OnCachesChanged();
        }
        finally
        {
            Busy = false;
        }
    }

    private void OnFilesChanged()
    {
        OnPropertyChanged(nameof(FilesSelectedText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnCachesChanged()
    {
        OnPropertyChanged(nameof(CachesSelectedText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void DeleteFiles()
    {
        var selected = Files.Where(f => f.IsSelected).ToList();
        var list = string.Join("\n", selected.Take(12).Select(f => $"•  {f.Name}  ({f.SizeText})"));
        if (selected.Count > 12) list += "\n…";
        if (!Dialogs.Confirm(Loc.T("files.confirmDelete.title"), Loc.F("files.confirmDelete.message", list), Loc.T("files.confirmDelete.yes"), Loc.T("common.cancel"), true)) return;
        StepRunner.Run(Loc.T("files.deleteHeading"), selected.Select(f => (IStep)new FileActionStep(f.Path, f.Size, null)).ToList());
        loadedTabs.Remove("downloads");
        LoadTab();
    }

    private void MoveFiles()
    {
        var target = Targets.FirstOrDefault(t => t.IsSelected);
        if (target is null) return;
        var selected = Files.Where(f => f.IsSelected).ToList();
        StepRunner.Run(Loc.F("files.moveHeading", target.Root.TrimEnd('\\')),
            selected.Select(f => (IStep)new FileActionStep(f.Path, f.Size, target.Root)).ToList());
        loadedTabs.Remove("downloads");
        LoadTab();
    }

    private void DeleteCaches()
    {
        var selected = Caches.Where(c => c.IsSelected).ToList();
        StepRunner.Run(Loc.T("cache.heading"), selected.Select(c => (IStep)new FolderDeleteStep(c.Name, c.Path, c.Size)).ToList());
        loadedTabs.Remove("caches");
        LoadTab();
    }

    [GeneratedRegex(@"^\d{3}\.\d{2}.*(desktop|notebook).*whql.*\.exe$|^(amd-software|radeon-software|whql-amd).*\.exe$|^gfx_win.*\.exe$", RegexOptions.IgnoreCase)]
    private static partial Regex DriverInstaller();
}
