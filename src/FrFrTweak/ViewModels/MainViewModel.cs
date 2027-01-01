using System.Diagnostics;
using System.Windows.Input;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private string page = "home";
    private bool restartRequired;

    private MainViewModel()
    {
        Tweaks = new TweaksViewModel();
        Games = new GamesViewModel();
        Network = new NetworkViewModel();
        Update = new UpdateViewModel();
        Home = new HomeViewModel(this);
        Cleanup = new CleanupViewModel();
        Disk = new DiskViewModel();
        History = new HistoryViewModel();
        Settings = new SettingsViewModel();
        IsAdmin = SystemInfoService.IsAdmin();
        ToggleLanguageCommand = new RelayCommand(ToggleLanguage);
        RestartCommand = new RelayCommand(Restart);
        DismissRestartCommand = new RelayCommand(() => RestartRequired = false);
        NavigateCommand = new RelayCommand(p => Page = p as string ?? "home");
    }

    public static MainViewModel Instance { get; } = new();

    public HomeViewModel Home { get; }
    public TweaksViewModel Tweaks { get; }
    public GamesViewModel Games { get; }
    public NetworkViewModel Network { get; }
    public UpdateViewModel Update { get; }
    public CleanupViewModel Cleanup { get; }
    public DiskViewModel Disk { get; }
    public HistoryViewModel History { get; }
    public SettingsViewModel Settings { get; }
    public AccountsViewModel Accounts { get; } = new();
    public bool IsAdmin
    {
        get => isAdmin;
        set => Set(ref isAdmin, value);
    }

    private bool isAdmin;
    public ICommand ToggleLanguageCommand { get; }
    public ICommand RestartCommand { get; }
    public ICommand DismissRestartCommand { get; }
    public ICommand NavigateCommand { get; }

    public string Page
    {
        get => page;
        set
        {
            if (!Set(ref page, value)) return;
            OnPropertyChanged(nameof(CurrentPage));
            if (CurrentPage is IPage target) target.Activate();
        }
    }

    public object CurrentPage => page switch
    {
        "tweaks" => Tweaks,
        "games" => Games,
        "network" => Network,
        "cleanup" => Cleanup,
        "disk" => Disk,
        "history" => History,
        "settings" => Settings,
        "accounts" => Accounts,
        _ => Home
    };

    public bool RestartRequired
    {
        get => restartRequired;
        set => Set(ref restartRequired, value);
    }

    public void RefreshAll()
    {
        Tweaks.Refresh();
        foreach (var game in Games.Games) game.Refresh();
        History.Load();
        Home.Activate();
    }

    private void ToggleLanguage()
    {
        var next = Loc.Instance.IsArabic ? "en" : "ar";
        SettingsService.Current.Language = next;
        SettingsService.Save();
        Loc.Instance.SetLanguage(next);
        Settings.Reload();
    }

    private void Restart()
    {
        if (!Dialogs.Confirm(Loc.T("restart.title"), Loc.T("restart.message"), Loc.T("restart.now"), Loc.T("common.later"))) return;
        Process.Start(new ProcessStartInfo(CommandRunner.System32("shutdown.exe"), "/r /t 5") { CreateNoWindow = true, UseShellExecute = false });
    }
}

public interface IPage
{
    void Activate();
}
