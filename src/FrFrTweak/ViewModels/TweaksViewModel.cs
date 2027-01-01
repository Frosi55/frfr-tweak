using System.Collections.ObjectModel;
using System.Windows.Input;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;
using FrFrTweak.Tweaks;

namespace FrFrTweak.ViewModels;

public sealed class TweakItemViewModel : ObservableObject
{
    private readonly Action selectionChanged;
    private bool isSelected;
    private bool isApplied;
    private string? unavailable;

    public TweakItemViewModel(Tweak tweak, Action selectionChanged)
    {
        Tweak = tweak;
        this.selectionChanged = selectionChanged;
        Loc.Instance.LanguageChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    public Tweak Tweak { get; }
    public string Title => Tweak.Title;
    public string WhatItDoes => Tweak.WhatItDoes;
    public string Notice => Tweak.Notice;
    public string? Extra => Tweak.Extra;
    public string RiskText => RiskInfo.Label(Tweak.Risk);
    public string RiskKind => RiskInfo.Kind(Tweak.Risk);
    public bool IsAvailable => unavailable is null;
    public string? UnavailableReason => unavailable;

    public string StatusText => !IsAvailable ? Loc.T("status.unavailable") : Loc.T(isApplied ? "status.applied" : "status.notApplied");
    public string StatusKind => !IsAvailable ? "neutral" : isApplied ? "ok" : "neutral";

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (Set(ref isSelected, value && IsAvailable)) selectionChanged();
        }
    }

    public bool IsApplied => isApplied;

    public void Refresh(SystemInfo info)
    {
        unavailable = Tweak.UnavailableReason(info);
        try
        {
            isApplied = IsAvailable && Tweak.IsApplied();
        }
        catch
        {
            isApplied = false;
        }

        if (!IsAvailable) isSelected = false;
        OnPropertyChanged(string.Empty);
    }
}

public sealed class TweakGroup : ObservableObject
{
    private bool isExpanded;

    public TweakGroup(TweakCategory category, IEnumerable<TweakItemViewModel> items)
    {
        Category = category;
        Items = new ObservableCollection<TweakItemViewModel>(items);
        isExpanded = category != TweakCategory.Optional;
        ToggleAllCommand = new RelayCommand(ToggleAll);
    }

    public TweakCategory Category { get; }
    private string Key => Category.ToString().ToLowerInvariant();
    public string Title => Loc.T($"cat.{Key}");
    public string Description => Loc.T($"cat.{Key}.text");
    public string Icon => Category switch
    {
        TweakCategory.Gaming => "",
        TweakCategory.Windows => "",
        TweakCategory.Services => "",
        TweakCategory.Power => "",
        TweakCategory.Network => "",
        _ => ""
    };

    public ObservableCollection<TweakItemViewModel> Items { get; }
    public ICommand ToggleAllCommand { get; }
    public int AppliedCount => Items.Count(i => i.IsApplied);
    public int AvailableCount => Items.Count(i => i.IsAvailable);
    public double AppliedPercent => AvailableCount == 0 ? 0 : AppliedCount * 100.0 / AvailableCount;
    public string AppliedText => Loc.F("tweaks.groupApplied", AppliedCount, AvailableCount);
    public bool IsOptional => Category == TweakCategory.Optional;

    public bool IsExpanded
    {
        get => isExpanded;
        set => Set(ref isExpanded, value);
    }

    private void ToggleAll()
    {
        var candidates = Items.Where(i => i.IsAvailable && !i.IsApplied).ToList();
        var select = candidates.Any(i => !i.IsSelected);
        foreach (var item in candidates) item.IsSelected = select;
    }

    public void Notify() => OnPropertyChanged(string.Empty);
}

public sealed class TweaksViewModel : ObservableObject, IPage
{
    private bool loading;

    public TweaksViewModel()
    {
        var items = TweakCatalog.All.Select(t => new TweakItemViewModel(t, OnSelectionChanged)).ToList();
        foreach (var group in items.GroupBy(i => i.Tweak.Category).OrderBy(g => g.Key)) Groups.Add(new TweakGroup(group.Key, group));
        PresetCommand = new RelayCommand(p => ApplyPreset(p as string));
        RunCommand = new RelayCommand(Run, () => SelectedCount > 0);
        ExpandAllCommand = new RelayCommand(() => SetExpanded(true));
        CollapseAllCommand = new RelayCommand(() => SetExpanded(false));
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            foreach (var group in Groups) group.Notify();
            OnPropertyChanged(nameof(SelectedText));
            OnPropertyChanged(nameof(ScoreText));
        };
    }

    public ObservableCollection<TweakGroup> Groups { get; } = [];
    public ICommand PresetCommand { get; }
    public ICommand RunCommand { get; }
    public ICommand ExpandAllCommand { get; }
    public ICommand CollapseAllCommand { get; }

    public double Score
    {
        get
        {
            var recommended = AllItems.Where(i => i.IsAvailable && i.Tweak.Preset <= Preset.Balanced).ToList();
            return recommended.Count == 0 ? 0 : Math.Round(recommended.Count(i => i.IsApplied) * 100.0 / recommended.Count);
        }
    }

    public string ScoreText => Loc.F("tweaks.score", Score);

    public IReadOnlyList<string> AppliedIds => AllItems.Where(i => i.IsApplied).Select(i => i.Tweak.Id).ToList();

    public int SelectIds(IEnumerable<string> ids)
    {
        var set = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        foreach (var item in AllItems)
        {
            item.IsSelected = set.Contains(item.Tweak.Id) && item.IsAvailable && !item.IsApplied;
            if (item.IsSelected) count++;
        }

        OnSelectionChanged();
        return count;
    }

    private void SetExpanded(bool value)
    {
        foreach (var group in Groups) group.IsExpanded = value;
    }

    public bool Loading
    {
        get => loading;
        private set => Set(ref loading, value);
    }

    private IEnumerable<TweakItemViewModel> AllItems => Groups.SelectMany(g => g.Items);
    public int SelectedCount => AllItems.Count(i => i.IsSelected);
    public string SelectedText => Loc.F("tweaks.selected", SelectedCount);

    public void Activate() => Refresh();

    public event EventHandler? Refreshed;

    public async void Refresh()
    {
        if (Loading) return;
        Loading = true;
        try
        {
            var info = await Task.Run(() => SystemInfoService.Current);
            foreach (var item in AllItems) item.Refresh(info);
            foreach (var group in Groups) group.Notify();
            OnPropertyChanged(nameof(Score));
            OnPropertyChanged(nameof(ScoreText));
            OnSelectionChanged();
        }
        finally
        {
            Loading = false;
        }

        Refreshed?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyPreset(string? name)
    {
        var level = name switch
        {
            "light" => Preset.Light,
            "balanced" => Preset.Balanced,
            "maximum" => Preset.Maximum,
            _ => (Preset)0
        };
        foreach (var item in AllItems) item.IsSelected = level != 0 && item.IsAvailable && !item.IsApplied && item.Tweak.Preset <= level;
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Run()
    {
        var steps = AllItems.Where(i => i.IsSelected).Select(i => (IStep)i.Tweak).ToList();
        StepRunner.Run(Loc.T("tweaks.runHeading"), steps);
        foreach (var item in AllItems) item.IsSelected = false;
        Refresh();
    }
}
