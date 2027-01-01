using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.ViewModels;

public sealed class DriveItem(DiskInfo disk) : ObservableObject
{
    public string Name => string.IsNullOrWhiteSpace(disk.Label) ? disk.Root.TrimEnd('\\') : $"{disk.Root.TrimEnd('\\')}  {disk.Label}";
    public string MediaType => disk.MediaType == "Unknown" ? "" : disk.MediaType;
    public double UsedPercent => disk.UsedPercent;
    public bool IsLow => disk.IsLow;
    public string SpaceText => Loc.F("home.driveSpace", Format.Size(disk.Free), Format.Size(disk.Total));
}

public sealed record SpecTile(string Icon, string Label, string Value);

public sealed record CompareRow(string Label, string Before, string After, string Change, string Kind);

public sealed class HomeViewModel : ObservableObject, IPage
{
    private readonly MainViewModel main;
    private readonly DispatcherTimer timer;
    private SystemInfo? info;
    private bool loading;
    private bool measuring;
    private double cpu;
    private double ram;
    private string ramText = "";
    private string processText = "";
    private string uptimeText = "";
    private PerformanceSnapshot? baseline;

    public HomeViewModel(MainViewModel main)
    {
        this.main = main;
        OpenTweaksCommand = new RelayCommand(() => main.Page = "tweaks");
        OpenCleanupCommand = new RelayCommand(() => main.Page = "cleanup");
        OpenDiskCommand = new RelayCommand(() => main.Page = "disk");
        OpenGamesCommand = new RelayCommand(() => main.Page = "games");
        OpenNetworkCommand = new RelayCommand(() => main.Page = "network");
        BaselineCommand = new AsyncCommand(TakeBaselineAsync, () => !Measuring);
        CompareCommand = new AsyncCommand(CompareAsync, () => !Measuring && baseline is not null);
        baseline = PerformanceSnapshot.LoadBaseline();
        main.Tweaks.Refreshed += (_, _) => OnPropertyChanged(nameof(Score));
        Loc.Instance.LanguageChanged += (_, _) => Notify();
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) => Tick();
        timer.Start();
        LiveStats.CpuPercent();
        Tick();
        Activate();
    }

    public ObservableCollection<DriveItem> Drives { get; } = [];
    public ObservableCollection<SpecTile> Specs { get; } = [];
    public ObservableCollection<CompareRow> Comparison { get; } = [];
    public ICommand OpenTweaksCommand { get; }
    public ICommand OpenCleanupCommand { get; }
    public ICommand OpenDiskCommand { get; }
    public ICommand OpenGamesCommand { get; }
    public ICommand OpenNetworkCommand { get; }
    public ICommand BaselineCommand { get; }
    public ICommand CompareCommand { get; }

    public bool Loading
    {
        get => loading;
        private set => Set(ref loading, value);
    }

    public bool Measuring
    {
        get => measuring;
        private set
        {
            if (Set(ref measuring, value)) CommandManager.InvalidateRequerySuggested();
        }
    }

    public double Cpu
    {
        get => cpu;
        private set => Set(ref cpu, value);
    }

    public double Ram
    {
        get => ram;
        private set => Set(ref ram, value);
    }

    public string RamText
    {
        get => ramText;
        private set => Set(ref ramText, value);
    }

    public string ProcessText
    {
        get => processText;
        private set => Set(ref processText, value);
    }

    public string UptimeText
    {
        get => uptimeText;
        private set => Set(ref uptimeText, value);
    }

    public double Score => main.Tweaks.Score;
    public string Greeting => Loc.T(DateTime.Now.Hour switch
    {
        < 12 => "home.morning",
        < 18 => "home.afternoon",
        _ => "home.evening"
    });

    public double SystemDiskPercent => SystemDisk?.UsedPercent ?? 0;
    public string SystemDiskText => SystemDisk is null ? "-" : Loc.F("home.free", Format.Size(SystemDisk.Free));
    private DiskInfo? SystemDisk => info?.Disks.FirstOrDefault(d => string.Equals(d.Root, AppInfo.SystemDrive, StringComparison.OrdinalIgnoreCase));

    public string? LowSpaceWarning
    {
        get
        {
            var system = SystemDisk;
            return system is { IsLow: true } ? Loc.F("home.lowSpace", system.Root.TrimEnd('\\'), Format.Size(system.Free)) : null;
        }
    }

    public string Recommendation => info is null
        ? ""
        : Loc.T(info.IsLaptop ? "home.recommend.laptop" : "home.recommend.desktop");

    public bool HasBaseline => baseline is not null;
    public string BaselineText => baseline is null
        ? Loc.T("compare.none")
        : Loc.F("compare.taken", Format.Date(baseline.TakenAt));
    public bool HasComparison => Comparison.Count > 0;

    public async void Activate()
    {
        if (Loading) return;
        Loading = true;
        try
        {
            info = await Task.Run(SystemInfoService.Refresh);
            Drives.Clear();
            foreach (var disk in info.Disks) Drives.Add(new DriveItem(disk));
            Notify();
        }
        finally
        {
            Loading = false;
        }
    }

    private void Tick()
    {
        if (main.Page != "home") return;
        Cpu = Math.Round(LiveStats.CpuPercent());
        var memory = LiveStats.Memory();
        Ram = memory.Percent;
        RamText = $"{Format.Size(memory.Used)} / {Format.Size(memory.Total)}";
        ProcessText = Loc.F("home.processes", LiveStats.ProcessCount());
        var uptime = LiveStats.Uptime();
        UptimeText = Loc.F("home.uptime", (int)uptime.TotalHours, uptime.Minutes);
    }

    private async Task TakeBaselineAsync()
    {
        Measuring = true;
        try
        {
            baseline = await PerformanceSnapshot.TakeAsync();
            baseline.SaveAsBaseline();
            Comparison.Clear();
            OnPropertyChanged(nameof(HasBaseline));
            OnPropertyChanged(nameof(BaselineText));
            OnPropertyChanged(nameof(HasComparison));
        }
        finally
        {
            Measuring = false;
        }
    }

    private async Task CompareAsync()
    {
        if (baseline is null) return;
        Measuring = true;
        try
        {
            var now = await PerformanceSnapshot.TakeAsync();
            Comparison.Clear();
            Comparison.Add(Row(Loc.T("compare.cpu"), baseline.IdleCpu, now.IdleCpu, v => $"{v:0.#}%"));
            Comparison.Add(Row(Loc.T("compare.ram"), baseline.RamUsed, now.RamUsed, v => Format.Size((long)v)));
            Comparison.Add(Row(Loc.T("compare.processes"), baseline.Processes, now.Processes, v => $"{v:0}"));
            Comparison.Add(Row(Loc.T("compare.services"), baseline.Services, now.Services, v => $"{v:0}"));
            if (baseline.Ping >= 0 && now.Ping >= 0) Comparison.Add(Row(Loc.T("compare.ping"), baseline.Ping, now.Ping, v => $"{v:0} ms"));
            OnPropertyChanged(nameof(HasComparison));
        }
        finally
        {
            Measuring = false;
        }
    }

    private static string Ltr(string text) => Loc.Instance.IsArabic ? $"‎{text}‎" : text;

    private static CompareRow Row(string label, double before, double after, Func<double, string> format)
    {
        var delta = after - before;
        var percent = before == 0 ? 0 : delta / before * 100;
        var kind = Math.Abs(percent) < 2 ? "neutral" : delta < 0 ? "ok" : "warn";
        var change = Math.Abs(percent) < 2 ? "≈" : $"{(delta < 0 ? "▼" : "▲")} {Math.Abs(percent):0}%";
        return new CompareRow(label, format(before), format(after), change, kind);
    }

    private void Notify()
    {
        Specs.Clear();
        if (info is not null)
        {
            Specs.Add(new SpecTile("", Loc.T("home.cpu"), $"{Ltr(info.Cpu)}\n{Loc.F("home.threads", info.Threads)}"));
            Specs.Add(new SpecTile("", Loc.T("home.gpu"), string.Join("\n", info.Gpus.Select(g => $"{Ltr(g.Name)}\n{Loc.F("home.driver", Ltr(g.Driver))}"))));
            Specs.Add(new SpecTile("", Loc.T("home.ram"), Format.Size(info.RamBytes)));
            Specs.Add(new SpecTile("", Loc.T("home.os"), Ltr(info.OsName)));
            Specs.Add(new SpecTile(info.IsLaptop ? "" : "", Loc.T("home.type"), Loc.T(info.IsLaptop ? "home.laptop" : "home.desktop")));
            Specs.Add(new SpecTile("", Loc.T("home.power"), string.IsNullOrEmpty(info.PowerPlan) ? "-" : Ltr(info.PowerPlan)));
        }

        OnPropertyChanged(string.Empty);
        var items = Drives.ToList();
        Drives.Clear();
        foreach (var item in items) Drives.Add(item);
        Tick();
    }
}
