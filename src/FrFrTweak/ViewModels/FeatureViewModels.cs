using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;
using FrFrTweak.Tweaks;
using Microsoft.Win32;

namespace FrFrTweak.ViewModels;

public sealed class GameItem : ObservableObject
{
    private readonly GamesViewModel owner;
    private bool optimized;

    public GameItem(DetectedGame game, GamesViewModel owner)
    {
        Game = game;
        this.owner = owner;
        Profile = new GameProfileTweak(game.Name, game.ExePath);
        Icon = IconLoader.Load(game.ExePath);
        OptimizeCommand = new RelayCommand(() => owner.Optimize([this]));
        RemoveCommand = new RelayCommand(() => owner.Remove(this));
        OpenFolderCommand = new RelayCommand(() => AppInfo.OpenFolder(Path.GetDirectoryName(game.ExePath) ?? ""));
        Refresh();
    }

    public DetectedGame Game { get; }
    public GameProfileTweak Profile { get; }
    public ImageSource? Icon { get; }
    public string Name => Game.Name;
    public string Source => Game.Source == "custom" ? Loc.T("games.custom") : Game.Source;
    public string ExePath => Game.ExePath;
    public bool IsCustom => Game.Source == "custom";
    public bool IsOptimized => optimized;
    public string StatusText => Loc.T(optimized ? "games.optimized" : "games.notOptimized");
    public string StatusKind => optimized ? "ok" : "neutral";
    public ICommand OptimizeCommand { get; }
    public ICommand RemoveCommand { get; }
    public ICommand OpenFolderCommand { get; }

    public void Refresh()
    {
        try
        {
            optimized = Profile.IsApplied();
        }
        catch
        {
            optimized = false;
        }

        OnPropertyChanged(string.Empty);
    }
}

public sealed class ModeAppItem(string name, GamesViewModel owner) : ObservableObject
{
    private bool running;

    public string Name => name;
    public ICommand RemoveCommand { get; } = new RelayCommand(() => owner.RemoveModeApp(name));

    public bool IsRunning
    {
        get => running;
        set
        {
            if (Set(ref running, value)) OnPropertyChanged(nameof(RunningText));
        }
    }

    public string RunningText => Loc.T(running ? "gamemode.running" : "gamemode.notRunning");
}

public sealed class RunningAppItem(RunningApp app, GamesViewModel owner)
{
    public string Name => app.ProcessName;
    public string Title => string.IsNullOrWhiteSpace(app.Title) ? app.ProcessName : app.Title;
    public ImageSource? Icon { get; } = app.Path is null ? null : IconLoader.Load(app.Path);
    public ICommand AddCommand { get; } = new RelayCommand(() => owner.AddModeApp(app.ProcessName));
}

public static class IconLoader
{
    public static ImageSource? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
    }
}

public sealed class GamesViewModel : ObservableObject, IPage
{
    private bool loading;
    private bool showPicker;
    private bool scanned;

    public GamesViewModel()
    {
        RescanCommand = new RelayCommand(() => Scan(true));
        AddGameCommand = new RelayCommand(AddGame);
        OptimizeAllCommand = new RelayCommand(() => Optimize(Games.Where(g => !g.IsOptimized).ToList()), () => Games.Any(g => !g.IsOptimized));
        TogglePickerCommand = new RelayCommand(TogglePicker);
        StartModeCommand = new AsyncCommand(StartModeAsync);
        StopModeCommand = new RelayCommand(StopMode);
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            foreach (var game in Games) game.Refresh();
            NotifyMode();
        };
        LoadModeApps();
    }

    public ObservableCollection<GameItem> Games { get; } = [];
    public ObservableCollection<ModeAppItem> ModeApps { get; } = [];
    public ObservableCollection<RunningAppItem> RunningApps { get; } = [];
    public ICommand RescanCommand { get; }
    public ICommand AddGameCommand { get; }
    public ICommand OptimizeAllCommand { get; }
    public ICommand TogglePickerCommand { get; }
    public ICommand StartModeCommand { get; }
    public ICommand StopModeCommand { get; }

    public bool Loading
    {
        get => loading;
        private set => Set(ref loading, value);
    }

    public bool ShowPicker
    {
        get => showPicker;
        private set => Set(ref showPicker, value);
    }

    public bool ModeActive => GameModeService.IsActive;
    public string ModeStatus => GameModeService.IsActive
        ? Loc.F("gamemode.active", GameModeService.ClosedApps.Count)
        : Loc.T("gamemode.inactive");

    public void Activate()
    {
        if (!scanned) Scan(false);
        RefreshRunning();
    }

    public async void Scan(bool force)
    {
        if (Loading) return;
        Loading = true;
        try
        {
            var found = await Task.Run(GameDetector.Detect);
            Games.Clear();
            foreach (var game in found) Games.Add(new GameItem(game, this));
            scanned = true;
        }
        finally
        {
            Loading = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public void Optimize(IReadOnlyList<GameItem> items)
    {
        if (items.Count == 0) return;
        StepRunner.Run(Loc.T("games.runHeading"), items.Select(i => (IStep)i.Profile).ToList());
        foreach (var game in Games) game.Refresh();
        CommandManager.InvalidateRequerySuggested();
    }

    public void Remove(GameItem item)
    {
        SettingsService.Current.CustomGames.RemoveAll(p => string.Equals(p, item.ExePath, StringComparison.OrdinalIgnoreCase));
        SettingsService.Save();
        Games.Remove(item);
    }

    public void AddModeApp(string name)
    {
        if (SettingsService.Current.GameModeApps.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        SettingsService.Current.GameModeApps.Add(name);
        SettingsService.Save();
        LoadModeApps();
    }

    public void RemoveModeApp(string name)
    {
        SettingsService.Current.GameModeApps.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        SettingsService.Save();
        LoadModeApps();
    }

    private void AddGame()
    {
        var dialog = new OpenFileDialog { Filter = Loc.T("games.filter") + " (*.exe)|*.exe", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        if (!SettingsService.Current.CustomGames.Contains(dialog.FileName, StringComparer.OrdinalIgnoreCase))
        {
            SettingsService.Current.CustomGames.Add(dialog.FileName);
            SettingsService.Save();
        }

        Scan(true);
    }

    private void LoadModeApps()
    {
        ModeApps.Clear();
        foreach (var name in SettingsService.Current.GameModeApps) ModeApps.Add(new ModeAppItem(name, this));
        RefreshRunning();
    }

    private void RefreshRunning()
    {
        try
        {
            var running = GameModeService.RunningFromList(ModeApps.Select(a => a.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var app in ModeApps) app.IsRunning = running.Contains(app.Name);
        }
        catch
        {
        }

        NotifyMode();
    }

    private void TogglePicker()
    {
        ShowPicker = !ShowPicker;
        if (!ShowPicker) return;
        RunningApps.Clear();
        var chosen = SettingsService.Current.GameModeApps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var app in GameModeService.RunningWindowApps().Where(a => !chosen.Contains(a.ProcessName))) RunningApps.Add(new RunningAppItem(app, this));
    }

    private async Task StartModeAsync()
    {
        var running = GameModeService.RunningFromList(SettingsService.Current.GameModeApps);
        if (running.Count == 0)
        {
            Dialogs.Info(Loc.T("gamemode.title"), Loc.T("gamemode.nothingRunning"));
            return;
        }

        if (!Dialogs.Confirm(Loc.T("gamemode.confirm.title"), Loc.F("gamemode.confirm.message", string.Join("\n", running.Select(r => "• " + r))),
                Loc.T("gamemode.start"), Loc.T("common.cancel"))) return;
        await GameModeService.StartAsync(SettingsService.Current.GameModeApps);
        RefreshRunning();
    }

    private void StopMode()
    {
        GameModeService.Stop();
        RefreshRunning();
    }

    private void NotifyMode()
    {
        OnPropertyChanged(nameof(ModeActive));
        OnPropertyChanged(nameof(ModeStatus));
    }
}

public sealed class PingRow : ObservableObject
{
    private PingResult? result;
    private bool busy;

    public PingRow(string name, string address, string icon)
    {
        Name = name;
        Address = address;
        Icon = icon;
    }

    public string Name { get; }
    public string Address { get; }
    public string Icon { get; }

    public bool Busy
    {
        get => busy;
        set => Set(ref busy, value);
    }

    public PingResult? Result
    {
        get => result;
        set
        {
            Set(ref result, value);
            OnPropertyChanged(string.Empty);
        }
    }

    public bool HasResult => result is not null;
    public string AverageText => result is null ? "-" : result.Received == 0 ? Loc.T("net.noReply") : result.Average < 1 ? "<1 ms" : $"{result.Average:0} ms";
    public string DetailText => result is null || result.Received == 0 ? "" : Loc.F("net.detail", result.Min.ToString("0"), result.Max.ToString("0"), result.Jitter.ToString("0.#"), result.LossPercent.ToString("0"));
    public double Bar => result is null || result.Received == 0 ? 0 : Math.Clamp(result.Average / 150 * 100, 3, 100);

    public string Quality => result is null ? "" : result.Received == 0 || result.LossPercent >= 10 ? "bad"
        : result.Average < 30 && result.Jitter < 5 ? "great"
        : result.Average < 60 && result.Jitter < 10 ? "good"
        : result.Average < 100 ? "ok" : "bad";

    public string QualityText => Quality.Length == 0 ? "" : Loc.T($"net.quality.{Quality}");
    public string QualityKind => Quality switch
    {
        "great" or "good" => "ok",
        "ok" => "info",
        "bad" => "danger",
        _ => "neutral"
    };
}

public sealed class DnsRow : ObservableObject
{
    private double? speed;
    private bool tested;

    public DnsRow(string name, string server, DnsProvider? provider, bool isCurrent)
    {
        Name = name;
        Server = server;
        Provider = provider;
        IsCurrent = isCurrent;
    }

    public string Name { get; }
    public string Server { get; }
    public DnsProvider? Provider { get; }
    public bool IsCurrent { get; }
    public bool IsBest { get; set; }
    public double? Speed => speed;
    public string SpeedText => !tested ? "-" : speed is null ? Loc.T("net.noReply") : $"{speed:0} ms";

    public void SetResult(double? value)
    {
        speed = value;
        tested = true;
        OnPropertyChanged(string.Empty);
    }

    public void Notify() => OnPropertyChanged(string.Empty);
}

public sealed class NetworkViewModel : ObservableObject, IPage
{
    private bool testing;
    private bool dnsTesting;
    private string? recommendation;
    private DnsProvider? recommended;

    public NetworkViewModel()
    {
        TestCommand = new AsyncCommand(TestPingAsync, () => !Testing);
        DnsTestCommand = new AsyncCommand(TestDnsAsync, () => !DnsTesting);
        UseDnsCommand = new RelayCommand(UseDns, () => recommended is not null);
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            foreach (var row in Pings) row.Result = row.Result;
            foreach (var row in Dns) row.Notify();
            OnPropertyChanged(string.Empty);
        };
    }

    public ObservableCollection<PingRow> Pings { get; } = [];
    public ObservableCollection<DnsRow> Dns { get; } = [];
    public ICommand TestCommand { get; }
    public ICommand DnsTestCommand { get; }
    public ICommand UseDnsCommand { get; }
    public string AdapterText { get; private set; } = "";

    public bool Testing
    {
        get => testing;
        private set => Set(ref testing, value);
    }

    public bool DnsTesting
    {
        get => dnsTesting;
        private set => Set(ref dnsTesting, value);
    }

    public string? Recommendation
    {
        get => recommendation;
        private set => Set(ref recommendation, value);
    }

    public string UseDnsText => recommended is null ? "" : Loc.F("net.dns.use", recommended.Name);

    public void Activate()
    {
        if (Pings.Count == 0) BuildRows();
    }

    private void BuildRows()
    {
        var adapters = NetworkTests.ActiveAdapters();
        var adapter = adapters.FirstOrDefault();
        AdapterText = adapter is null ? Loc.T("unavail.network") : Loc.F("net.adapter", adapter.Name);
        Pings.Clear();
        if (adapter?.Gateway is not null) Pings.Add(new PingRow(Loc.T("net.router"), adapter.Gateway, ""));
        Pings.Add(new PingRow("Cloudflare", "1.1.1.1", ""));
        Pings.Add(new PingRow("Google", "8.8.8.8", ""));
        Pings.Add(new PingRow("Quad9", "9.9.9.9", ""));

        Dns.Clear();
        var current = adapter?.Dns.FirstOrDefault();
        var currentProvider = NetworkTests.Providers.FirstOrDefault(p => p.Primary == current || p.Secondary == current);
        if (current is not null && currentProvider is null) Dns.Add(new DnsRow(Loc.T("net.dns.current"), current, null, true));
        foreach (var provider in NetworkTests.Providers) Dns.Add(new DnsRow(provider.Name, provider.Primary, provider, provider == currentProvider));
        OnPropertyChanged(nameof(AdapterText));
    }

    private async Task TestPingAsync()
    {
        if (Pings.Count == 0) BuildRows();
        Testing = true;
        try
        {
            foreach (var row in Pings)
            {
                row.Busy = true;
                row.Result = null;
            }

            await Task.WhenAll(Pings.Select(async row =>
            {
                row.Result = await NetworkTests.PingAsync(row.Address, 20, 150);
                row.Busy = false;
            }));
        }
        finally
        {
            Testing = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task TestDnsAsync()
    {
        if (Dns.Count == 0) BuildRows();
        DnsTesting = true;
        recommended = null;
        Recommendation = null;
        try
        {
            foreach (var row in Dns)
            {
                row.SetResult(await NetworkTests.DnsSpeedAsync(row.Server));
            }

            var current = Dns.FirstOrDefault(d => d.IsCurrent);
            var best = Dns.Where(d => d.Provider is not null && d.Speed is not null).OrderBy(d => d.Speed).FirstOrDefault();
            foreach (var row in Dns)
            {
                row.IsBest = row == best;
                row.Notify();
            }

            if (best is null) Recommendation = Loc.T("net.dns.failed");
            else if (best.IsCurrent) Recommendation = Loc.F("net.dns.alreadyBest", best.Name);
            else if (current?.Speed is not null && current.Speed - best.Speed < 8) Recommendation = Loc.F("net.dns.closeEnough", current.Name);
            else
            {
                recommended = best.Provider;
                Recommendation = Loc.F("net.dns.suggest", best.Name, best.SpeedText);
            }
        }
        finally
        {
            DnsTesting = false;
            OnPropertyChanged(nameof(UseDnsText));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void UseDns()
    {
        if (recommended is null) return;
        StepRunner.Run(Loc.T("net.dns.heading"), [new DnsChangeStep(recommended)]);
        recommended = null;
        Recommendation = null;
        OnPropertyChanged(nameof(UseDnsText));
        BuildRows();
    }
}

public sealed class UpdateViewModel : ObservableObject
{
    private bool available;
    private string message = "";
    private string? url;
    private Version? latest;

    public UpdateViewModel()
    {
        OpenCommand = new RelayCommand(() =>
        {
            if (url is not null) AppInfo.OpenUrl(url);
        });
        DismissCommand = new RelayCommand(() =>
        {
            Available = false;
            SettingsService.Current.SkippedVersion = latest?.ToString();
            SettingsService.Save();
        });
        CheckNowCommand = new AsyncCommand(() => CheckAsync(true));
    }

    public ICommand OpenCommand { get; }
    public ICommand DismissCommand { get; }
    public ICommand CheckNowCommand { get; }

    public bool Available
    {
        get => available;
        private set => Set(ref available, value);
    }

    public string Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    public async Task CheckAsync(bool manual)
    {
        if (!manual && !SettingsService.Current.CheckUpdates) return;
        if (!UpdateService.IsConfigured)
        {
            if (manual) Dialogs.Info(Loc.T("update.title"), Loc.T("update.notConfigured"));
            return;
        }

        try
        {
            var (version, link) = await UpdateService.LatestAsync();
            url = link;
            latest = version;
            if (version is not null && version > UpdateService.Current && (manual || SettingsService.Current.SkippedVersion != version.ToString()))
            {
                Message = Loc.F("update.available", version.ToString(3));
                Available = true;
            }
            else if (manual)
            {
                Dialogs.Info(Loc.T("update.title"), Loc.T("update.latest"));
            }
        }
        catch (Exception ex)
        {
            if (manual) Dialogs.Info(Loc.T("update.title"), Loc.F("update.failed", ex.Message));
        }
    }
}
