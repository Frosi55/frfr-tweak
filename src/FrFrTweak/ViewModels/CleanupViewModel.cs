using System.Collections.ObjectModel;
using System.Windows.Input;
using FrFrTweak.Cleanup;
using FrFrTweak.Core;
using FrFrTweak.Localization;

namespace FrFrTweak.ViewModels;

public sealed class CleanupItemViewModel : ObservableObject
{
    private readonly Action selectionChanged;
    private bool isSelected;
    private bool measuring;

    public CleanupItemViewModel(CleanupTask task, Action selectionChanged)
    {
        Task = task;
        this.selectionChanged = selectionChanged;
        Loc.Instance.LanguageChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    public CleanupTask Task { get; }
    public string Title => Task.Title;
    public string WhatItDoes => Task.WhatItDoes;
    public string Notice => Task.Notice;
    public string RiskText => RiskInfo.Label(Task.Risk);
    public string RiskKind => RiskInfo.Kind(Task.Risk);
    public bool HasContent => !Task.SizeIsKnown || Task.MeasuredBytes is > 0;

    public string SizeText =>
        measuring ? Loc.T("clean.measuring") :
        !Task.SizeIsKnown ? Loc.T("clean.sizeUnknown") :
        Task.MeasuredBytes is long bytes ? bytes > 0 ? Format.Size(bytes) : Loc.T("clean.empty") : "";

    public bool Measuring
    {
        get => measuring;
        set
        {
            if (Set(ref measuring, value)) OnPropertyChanged(nameof(SizeText));
        }
    }

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (Set(ref isSelected, value)) selectionChanged();
        }
    }

    public void NotifySize()
    {
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(HasContent));
    }
}

public sealed class CleanupViewModel : ObservableObject, IPage
{
    private bool scanning;
    private bool scanned;
    private CancellationTokenSource? cancellation;

    public CleanupViewModel()
    {
        foreach (var task in CleanupCatalog.Create()) Items.Add(new CleanupItemViewModel(task, OnSelectionChanged));
        ScanCommand = new AsyncCommand(ScanAsync, () => !Scanning);
        SelectAllCommand = new RelayCommand(() =>
        {
            foreach (var item in Items) item.IsSelected = item.HasContent;
        });
        RunCommand = new RelayCommand(Run, () => SelectedCount > 0 && !Scanning);
        Loc.Instance.LanguageChanged += (_, _) => OnSelectionChanged();
    }

    public ObservableCollection<CleanupItemViewModel> Items { get; } = [];
    public ICommand ScanCommand { get; }
    public ICommand SelectAllCommand { get; }
    public ICommand RunCommand { get; }

    public bool Scanning
    {
        get => scanning;
        private set => Set(ref scanning, value);
    }

    public int SelectedCount => Items.Count(i => i.IsSelected);

    public string SelectedText
    {
        get
        {
            var bytes = Items.Where(i => i.IsSelected).Sum(i => i.Task.MeasuredBytes ?? 0);
            return Loc.F("clean.selected", SelectedCount, Format.Size(bytes));
        }
    }

    public string TotalText => Loc.F("clean.total", Format.Size(Items.Sum(i => i.Task.MeasuredBytes ?? 0)));

    public void Activate()
    {
        if (!scanned) ScanCommand.Execute(null);
    }

    private async Task ScanAsync()
    {
        cancellation?.Cancel();
        cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        Scanning = true;
        scanned = true;
        try
        {
            foreach (var item in Items) item.Measuring = true;
            await System.Threading.Tasks.Task.WhenAll(Items.Select(item => System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    item.Task.MeasuredBytes = item.Task.Measure(token);
                }
                catch
                {
                    item.Task.MeasuredBytes = 0;
                }
            }, token).ContinueWith(_ =>
            {
                item.Measuring = false;
                item.NotifySize();
            }, TaskScheduler.FromCurrentSynchronizationContext())));
        }
        finally
        {
            Scanning = false;
            OnSelectionChanged();
            OnPropertyChanged(nameof(TotalText));
        }
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(TotalText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Run()
    {
        var steps = Items.Where(i => i.IsSelected).Select(i => (IStep)i.Task).ToList();
        StepRunner.Run(Loc.T("clean.runHeading"), steps);
        foreach (var item in Items) item.IsSelected = false;
        ScanCommand.Execute(null);
    }
}
