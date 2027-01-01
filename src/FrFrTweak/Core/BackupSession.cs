using System.IO;
using System.Text.Json;

namespace FrFrTweak.Core;

public sealed class UndoAction
{
    public string Type { get; set; } = "";
    public string? File { get; set; }
    public string? Arguments { get; set; }
    public string? Scheme { get; set; }
    public string? Subgroup { get; set; }
    public string? Setting { get; set; }
    public uint Value { get; set; }
    public string? Source { get; set; }
    public string? Destination { get; set; }
}

public sealed class ChangeRecord
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "";
    public DateTime AppliedAt { get; set; }
    public bool Undoable { get; set; }
    public bool Undone { get; set; }
    public long BytesFreed { get; set; }
    public List<RegistrySnapshot> Registry { get; set; } = [];
    public List<UndoAction> UndoActions { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

public sealed class BackupManifest
{
    public string AppVersion { get; set; } = "";
    public string Machine { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public bool RestorePointCreated { get; set; }
    public string? RestorePointError { get; set; }
    public List<ChangeRecord> Records { get; set; } = [];
}

public sealed class BackupSession
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly HashSet<string> exportedKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new();
    private bool powerPlanExported;
    private int exportCount;

    private BackupSession(string folder, BackupManifest manifest)
    {
        Folder = folder;
        Manifest = manifest;
        exportCount = Directory.Exists(RegistryFolder) ? Directory.GetFiles(RegistryFolder, "*.reg").Length : 0;
    }

    public static string BackupsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FrFr Tweak", "Backups");

    public string Folder { get; }
    public BackupManifest Manifest { get; }
    private string RegistryFolder => Path.Combine(Folder, "registry");
    private string ManifestPath => Path.Combine(Folder, "manifest.json");

    public static BackupSession Create()
    {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        var folder = Path.Combine(BackupsRoot, stamp);
        var suffix = 1;
        while (Directory.Exists(folder)) folder = Path.Combine(BackupsRoot, $"{stamp}_{suffix++}");
        Directory.CreateDirectory(Path.Combine(folder, "registry"));
        var manifest = new BackupManifest
        {
            AppVersion = AppInfo.Version,
            Machine = Environment.MachineName,
            CreatedAt = DateTime.Now
        };
        var session = new BackupSession(folder, manifest);
        session.Save();
        session.Log($"FrFr Tweak {AppInfo.Version} session started");
        return session;
    }

    public static BackupSession? Open(string folder)
    {
        var path = Path.Combine(folder, "manifest.json");
        if (!File.Exists(path)) return null;
        var manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(path));
        return manifest is null ? null : new BackupSession(folder, manifest);
    }

    public void Log(string message)
    {
        lock (gate)
        {
            File.AppendAllText(Path.Combine(Folder, "log.txt"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
    }

    public void ExportKey(string hive, string path)
    {
        var full = $"{hive}\\{path}";
        lock (gate)
        {
            if (!exportedKeys.Add(full)) return;
        }

        if (!RegistryStore.KeyExists(hive, path))
        {
            Log($"Key did not exist before change: {full}");
            return;
        }

        var file = Path.Combine(RegistryFolder, $"{Interlocked.Increment(ref exportCount):000}.reg");
        CommandRunner.Run(CommandRunner.System32("reg.exe"), $"export \"{full}\" \"{file}\" /y", 60_000);
        Log($"Exported {full} -> {Path.GetFileName(file)}");
    }

    public void ExportPowerPlan()
    {
        lock (gate)
        {
            if (powerPlanExported) return;
            powerPlanExported = true;
        }

        var active = PowerApi.GetActiveScheme();
        var file = Path.Combine(Folder, "power-plan.pow");
        CommandRunner.Run(CommandRunner.System32("powercfg.exe"), $"/export \"{file}\" {active}", 60_000);
        Log($"Exported power plan {active}");
    }

    public ChangeRecord BeginRecord(string id, string title, string kind, bool undoable) => new()
    {
        Id = id,
        Title = title,
        Kind = kind,
        Undoable = undoable,
        AppliedAt = DateTime.Now
    };

    public void Commit(ChangeRecord record)
    {
        lock (gate)
        {
            Manifest.Records.Add(record);
        }

        Save();
        Log($"Committed {record.Kind} '{record.Id}'");
    }

    public void Save()
    {
        lock (gate)
        {
            File.WriteAllText(ManifestPath, JsonSerializer.Serialize(Manifest, JsonOptions));
        }
    }
}

public sealed class ChangeContext(BackupSession session, ChangeRecord record)
{
    public BackupSession Session => session;

    public void Set(RegValue value)
    {
        session.ExportKey(value.Hive, value.Path);
        var known = record.Registry.Any(s =>
            s.Hive == value.Hive &&
            string.Equals(s.Path, value.Path, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(s.Name, value.Name, StringComparison.OrdinalIgnoreCase));
        if (!known) record.Registry.Add(RegistryStore.Read(value.Hive, value.Path, value.Name));
        RegistryStore.Write(value);
        session.Log($"SET {value.Hive}\\{value.Path} [{value.Name}] = {value.Display}");
    }

    public void AddUndo(UndoAction action) => record.UndoActions.Add(action);

    public void Note(string text)
    {
        record.Notes.Add(text);
        session.Log(text);
    }
}
