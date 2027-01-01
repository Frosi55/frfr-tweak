using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;
using FrFrTweak.Views;

namespace FrFrTweak.ViewModels;

public sealed class RunStepItem(IStep step, int number) : ObservableObject
{
    private string state = "pending";
    private string? message;

    public IStep Step => step;
    public int Number => number;
    public string Title => step.Title;
    public string WhatItDoes => step.WhatItDoes;
    public string Notice => step.Notice;
    public string? Extra => step.Extra;
    public string RiskText => RiskInfo.Label(step.Risk);
    public string RiskKind => RiskInfo.Kind(step.Risk);
    public StepResult? Result { get; private set; }

    public string State
    {
        get => state;
        set
        {
            if (!Set(ref state, value)) return;
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(StateKind));
        }
    }

    public string StateText => Loc.T($"state.{state}");

    public string StateKind => state switch
    {
        "done" => "ok",
        "partial" => "warn",
        "failed" => "danger",
        "running" => "info",
        _ => "neutral"
    };

    public string? Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    public void Complete(StepResult result)
    {
        Result = result;
        Message = result.Message;
        State = result.Status switch
        {
            StepStatus.Done => "done",
            StepStatus.Partial => "partial",
            StepStatus.Skipped => "skipped",
            _ => "failed"
        };
    }
}

public sealed class RunSummary
{
    public int Done { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public long Freed { get; set; }
    public bool RestartNeeded { get; set; }
    public bool Cancelled { get; set; }
}

public sealed class RunViewModel : ObservableObject
{
    private readonly CancellationTokenSource cancellation = new();
    private TaskCompletionSource<bool>? decision;
    private string phase = "review";
    private RunStepItem? current;
    private string backupStatus = "";
    private string? backupFolder;
    private bool stopRequested;

    public RunViewModel(string heading, IEnumerable<IStep> steps)
    {
        Heading = heading;
        var number = 1;
        foreach (var step in steps) Steps.Add(new RunStepItem(step, number++));
        StepByStepCommand = new AsyncCommand(() => StartAsync(true));
        RunAllCommand = new AsyncCommand(() => StartAsync(false));
        ApplyCommand = new RelayCommand(() => decision?.TrySetResult(true));
        SkipCommand = new RelayCommand(() => decision?.TrySetResult(false));
        StopCommand = new RelayCommand(Stop);
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke());
        OpenBackupCommand = new RelayCommand(() => AppInfo.OpenFolder(backupFolder ?? ""));
    }

    public event Action? CloseRequested;

    public string Heading { get; }
    public ObservableCollection<RunStepItem> Steps { get; } = [];
    public RunSummary Summary { get; } = new();
    public ICommand StepByStepCommand { get; }
    public ICommand RunAllCommand { get; }
    public ICommand ApplyCommand { get; }
    public ICommand SkipCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand CloseCommand { get; }
    public ICommand OpenBackupCommand { get; }

    public string Phase
    {
        get => phase;
        private set => Set(ref phase, value);
    }

    public bool IsBusy => Phase is "backup" or "running";

    public RunStepItem? Current
    {
        get => current;
        private set
        {
            if (Set(ref current, value)) OnPropertyChanged(nameof(ProgressText));
        }
    }

    public string ProgressText => Current is null ? "" : Loc.F("run.stepOf", Current.Number, Steps.Count);

    public string BackupStatus
    {
        get => backupStatus;
        private set => Set(ref backupStatus, value);
    }

    public string? BackupFolder
    {
        get => backupFolder;
        private set => Set(ref backupFolder, value);
    }

    public string SummaryText => Summary.Cancelled
        ? Loc.T("run.cancelled")
        : Loc.F("run.summary", Summary.Done, Summary.Skipped, Summary.Failed);

    public string FreedText => Summary.Freed > 0 ? Loc.F("run.freed", Format.Size(Summary.Freed)) : "";

    public bool CanClose => !IsBusy && Phase != "step";

    private void Stop()
    {
        stopRequested = true;
        decision?.TrySetResult(false);
        if (Phase == "review") CloseRequested?.Invoke();
    }

    private void SetPhase(string value)
    {
        Phase = value;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanClose));
    }

    private async Task StartAsync(bool stepByStep)
    {
        SetPhase("backup");
        BackupStatus = Loc.T("run.backup.folder");
        var session = await Task.Run(BackupSession.Create);
        BackupFolder = session.Folder;

        if (SettingsService.Current.CreateRestorePoint)
        {
            BackupStatus = Loc.T("run.backup.restorePoint");
            var (ok, error) = await Task.Run(() => RestorePointService.Create($"FrFr Tweak {DateTime.Now:yyyy-MM-dd HH:mm}"));
            session.Manifest.RestorePointCreated = ok;
            session.Manifest.RestorePointError = error;
            session.Save();
            session.Log(ok ? "Restore point created" : $"Restore point failed: {error}");
            if (!ok && !Dialogs.Confirm(Loc.T("run.rp.failed.title"), Loc.F("run.rp.failed.message", error),
                    Loc.T("common.continue"), Loc.T("common.cancel")))
            {
                Summary.Cancelled = true;
                Finish();
                return;
            }
        }

        var context = new StepContext
        {
            Session = session,
            Ask = (title, message) => Dialogs.Confirm(title, message)
        };

        foreach (var item in Steps)
        {
            if (stopRequested) break;
            Current = item;
            if (stepByStep)
            {
                SetPhase("step");
                decision = new TaskCompletionSource<bool>();
                var apply = await decision.Task;
                if (stopRequested) break;
                if (!apply)
                {
                    item.Complete(StepResult.Skipped(Loc.T("result.skippedByUser")));
                    session.Log($"Skipped by user: {item.Title}");
                    Summary.Skipped++;
                    continue;
                }
            }

            SetPhase("running");
            item.State = "running";
            StepResult result;
            try
            {
                result = await item.Step.RunAsync(context, cancellation.Token);
            }
            catch (Exception ex)
            {
                result = StepResult.Failed(ex.Message);
            }

            item.Complete(result);
            switch (result.Status)
            {
                case StepStatus.Done or StepStatus.Partial:
                    Summary.Done++;
                    Summary.Freed += result.BytesFreed;
                    if (item.Step.RequiresRestart) Summary.RestartNeeded = true;
                    break;
                case StepStatus.Skipped:
                    Summary.Skipped++;
                    break;
                default:
                    Summary.Failed++;
                    break;
            }
        }

        foreach (var item in Steps.Where(s => s.State == "pending"))
        {
            item.Complete(StepResult.Skipped(Loc.T("result.notRun")));
            Summary.Skipped++;
        }

        session.Log($"Session finished: {Summary.Done} done, {Summary.Skipped} skipped, {Summary.Failed} failed");
        Finish();
    }

    private void Finish()
    {
        Current = null;
        SetPhase("done");
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(FreedText));
    }
}

public static class StepRunner
{
    public static RunSummary? Run(string heading, IReadOnlyList<IStep> steps)
    {
        if (steps.Count == 0)
        {
            Dialogs.Info(Loc.T("run.nothing.title"), Loc.T("run.nothing.message"));
            return null;
        }

        var model = new RunViewModel(heading, steps);
        var window = new RunWindow(model) { Owner = Application.Current.MainWindow };
        window.ShowDialog();
        var summary = model.Summary;
        if (summary.RestartNeeded) MainViewModel.Instance.RestartRequired = true;
        MainViewModel.Instance.RefreshAll();
        return summary;
    }
}
