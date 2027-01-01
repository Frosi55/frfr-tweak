using System.IO;
using System.Windows.Input;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.ViewModels;

public sealed class SettingsViewModel : ObservableObject, IPage
{
    public SettingsViewModel()
    {
        OpenBackupsCommand = new RelayCommand(() =>
        {
            Directory.CreateDirectory(BackupSession.BackupsRoot);
            AppInfo.OpenFolder(BackupSession.BackupsRoot);
        });
        OpenRepositoryCommand = new RelayCommand(() => AppInfo.OpenUrl(AppInfo.RepositoryUrl));
        ExportCommand = new RelayCommand(Export);
        ImportCommand = new RelayCommand(Import);
    }

    public ICommand OpenBackupsCommand { get; }
    public ICommand OpenRepositoryCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand CheckUpdateCommand => MainViewModel.Instance.Update.CheckNowCommand;

    public bool CheckUpdates
    {
        get => SettingsService.Current.CheckUpdates;
        set
        {
            SettingsService.Current.CheckUpdates = value;
            SettingsService.Save();
            OnPropertyChanged();
        }
    }

    private static readonly System.Text.Json.JsonSerializerOptions ExportOptions = new() { WriteIndented = true };

    private void Export()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"FrFr-Tweak-{DateTime.Now:yyyy-MM-dd}.frfr.json",
            Filter = "FrFr Tweak (*.frfr.json)|*.frfr.json|JSON (*.json)|*.json"
        };
        if (dialog.ShowDialog() != true) return;
        var current = SettingsService.Current;
        var data = new SettingsExport
        {
            Tweaks = MainViewModel.Instance.Tweaks.AppliedIds.ToList(),
            GameModeApps = current.GameModeApps.ToList(),
            CustomGames = current.CustomGames.ToList(),
            Theme = current.Theme,
            Language = Loc.Instance.Language,
            CreateRestorePoint = current.CreateRestorePoint
        };
        File.WriteAllText(dialog.FileName, System.Text.Json.JsonSerializer.Serialize(data, ExportOptions));
        Dialogs.Info(Loc.T("transfer.exported.title"), Loc.F("transfer.exported.message", data.Tweaks.Count, dialog.FileName));
    }

    private void Import()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "FrFr Tweak (*.frfr.json;*.json)|*.frfr.json;*.json", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        SettingsExport? data;
        try
        {
            data = System.Text.Json.JsonSerializer.Deserialize<SettingsExport>(File.ReadAllText(dialog.FileName));
        }
        catch
        {
            data = null;
        }

        if (data is null || data.App != "FrFr Tweak")
        {
            Dialogs.Error(Loc.T("transfer.invalid"));
            return;
        }

        var current = SettingsService.Current;
        foreach (var app in data.GameModeApps.Where(a => !current.GameModeApps.Contains(a, StringComparer.OrdinalIgnoreCase))) current.GameModeApps.Add(app);
        foreach (var game in data.CustomGames.Where(g => File.Exists(g) && !current.CustomGames.Contains(g, StringComparer.OrdinalIgnoreCase))) current.CustomGames.Add(game);
        current.CreateRestorePoint = data.CreateRestorePoint || current.CreateRestorePoint;
        SettingsService.Save();
        var main = MainViewModel.Instance;
        var selected = main.Tweaks.SelectIds(data.Tweaks);
        Dialogs.Info(Loc.T("transfer.imported.title"), Loc.F("transfer.imported.message", selected));
        Reload();
        if (selected > 0) main.Page = "tweaks";
    }
    public string VersionText => $"FrFr Tweak v{AppInfo.Version}";
    public string RepositoryUrl => AppInfo.RepositoryUrl;
    public string BackupsPath => BackupSession.BackupsRoot;

    public string Theme
    {
        get => SettingsService.Current.Theme;
        set
        {
            if (value is null || value == SettingsService.Current.Theme) return;
            SettingsService.Current.Theme = value;
            SettingsService.Save();
            ThemeManager.Apply(value);
            OnPropertyChanged();
        }
    }

    public string Language
    {
        get => Loc.Instance.Language;
        set
        {
            if (value is null || value == Loc.Instance.Language) return;
            SettingsService.Current.Language = value;
            SettingsService.Save();
            Loc.Instance.SetLanguage(value);
            OnPropertyChanged();
        }
    }

    public bool CreateRestorePoint
    {
        get => SettingsService.Current.CreateRestorePoint;
        set
        {
            if (!value && !Dialogs.Confirm(Loc.T("settings.rpOff.title"), Loc.T("settings.rpOff.message"), Loc.T("settings.rpOff.yes"), Loc.T("common.cancel")))
            {
                OnPropertyChanged();
                return;
            }

            SettingsService.Current.CreateRestorePoint = value;
            SettingsService.Save();
            OnPropertyChanged();
        }
    }

    public void Activate() => Reload();

    public void Reload() => OnPropertyChanged(string.Empty);
}
