using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.ViewModels;

public sealed class RecordItem : ObservableObject
{
    private readonly SessionItem owner;

    public RecordItem(SessionItem owner, ChangeRecord record)
    {
        this.owner = owner;
        Record = record;
        UndoCommand = new AsyncCommand(() => owner.UndoAsync([this]), () => CanUndo);
    }

    public ChangeRecord Record { get; }
    public string Title => Record.Title;
    public string Time => Record.AppliedAt.ToString("HH:mm:ss");
    public string KindText => Loc.T($"history.kind.{Record.Kind}");
    public string? Detail => Record.BytesFreed > 0 ? Loc.F("history.freed", Format.Size(Record.BytesFreed)) : Record.Notes.LastOrDefault();
    public bool CanUndo => Record.Undoable && !Record.Undone;
    public bool IsUndone => Record.Undone;
    public string StatusText => Record.Undone ? Loc.T("history.undone") : Record.Undoable ? Loc.T("history.active") : Loc.T("history.permanent");
    public string StatusKind => Record.Undone ? "neutral" : Record.Undoable ? "ok" : "info";
    public ICommand UndoCommand { get; }

    public void Notify() => OnPropertyChanged(string.Empty);
}

public sealed class SessionItem : ObservableObject
{
    private readonly BackupSession session;

    public SessionItem(BackupSession session)
    {
        this.session = session;
        foreach (var record in session.Manifest.Records) Records.Add(new RecordItem(this, record));
        UndoAllCommand = new AsyncCommand(() => UndoAsync(Records.Where(r => r.CanUndo).ToList()), () => Records.Any(r => r.CanUndo));
        OpenFolderCommand = new RelayCommand(() => AppInfo.OpenFolder(session.Folder));
    }

    public ObservableCollection<RecordItem> Records { get; } = [];
    public string DateText => Format.Date(session.Manifest.CreatedAt);
    public string RestorePointText => Loc.T(session.Manifest.RestorePointCreated ? "history.rpYes" : "history.rpNo");
    public string RestorePointKind => session.Manifest.RestorePointCreated ? "ok" : "warn";
    public string CountText => Loc.F("history.count", Records.Count);
    public ICommand UndoAllCommand { get; }
    public ICommand OpenFolderCommand { get; }

    public async Task UndoAsync(List<RecordItem> items)
    {
        if (items.Count == 0) return;
        var list = string.Join("\n", items.Take(12).Select(i => $"•  {i.Title}"));
        if (!Dialogs.Confirm(Loc.T("history.confirm.title"), Loc.F("history.confirm.message", list), Loc.T("history.undo"), Loc.T("common.cancel"))) return;
        var errors = await Task.Run(() => items.SelectMany(i => UndoService.Undo(session, i.Record)).ToList());
        foreach (var item in items) item.Notify();
        if (items.Any(i => i.Record.Id is "gpu-scheduling")) MainViewModel.Instance.RestartRequired = true;
        Dialogs.Info(Loc.T("history.done.title"), errors.Count == 0
            ? Loc.T("history.done.ok")
            : Loc.F("history.done.errors", string.Join("\n", errors.Take(8))));
        MainViewModel.Instance.Tweaks.Refresh();
    }
}

public sealed class HistoryViewModel : ObservableObject, IPage
{
    public HistoryViewModel()
    {
        RefreshCommand = new RelayCommand(Load);
        OpenSystemRestoreCommand = new RelayCommand(RestorePointService.OpenSystemRestore);
        OpenRootCommand = new RelayCommand(() =>
        {
            Directory.CreateDirectory(BackupSession.BackupsRoot);
            AppInfo.OpenFolder(BackupSession.BackupsRoot);
        });
        Loc.Instance.LanguageChanged += (_, _) => Load();
    }

    public ObservableCollection<SessionItem> Sessions { get; } = [];
    public ICommand RefreshCommand { get; }
    public ICommand OpenSystemRestoreCommand { get; }
    public ICommand OpenRootCommand { get; }
    public bool IsEmpty => Sessions.Count == 0;

    public void Activate() => Load();

    public void Load()
    {
        Sessions.Clear();
        if (Directory.Exists(BackupSession.BackupsRoot))
        {
            foreach (var folder in Directory.GetDirectories(BackupSession.BackupsRoot).OrderByDescending(f => f))
            {
                try
                {
                    var session = BackupSession.Open(folder);
                    if (session is not null && session.Manifest.Records.Count > 0) Sessions.Add(new SessionItem(session));
                }
                catch
                {
                }
            }
        }

        OnPropertyChanged(nameof(IsEmpty));
    }
}
