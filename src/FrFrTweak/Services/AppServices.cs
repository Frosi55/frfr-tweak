using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Views;

namespace FrFrTweak.Services;

public sealed class AppSettings
{
    public string Theme { get; set; } = "system";
    public string Language { get; set; } = "";
    public bool CreateRestorePoint { get; set; } = true;
    public string? PowerSchemeGuid { get; set; }
    public bool CheckUpdates { get; set; } = true;
    public string? SkippedVersion { get; set; }
    public List<string> GameModeApps { get; set; } = [];
    public List<string> CustomGames { get; set; } = [];
    public string? BaselineJson { get; set; }
}

public static class SettingsService
{
    private static readonly string FilePath = Path.Combine(AppInfo.DataFolder, "settings.json");

    public static AppSettings Current { get; } = Load();

    public static void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
        }

        return new AppSettings();
    }
}

public static class ThemeManager
{
    public static bool IsDark { get; private set; }

    public static event EventHandler? ThemeChanged;

    public static void Apply(string mode)
    {
        IsDark = mode == "dark" || (mode == "system" && SystemPrefersDark());
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var palette = new ResourceDictionary
        {
            Source = new Uri($"/FrFr-Tweak;component/Themes/{(IsDark ? "Dark" : "Light")}.xaml", UriKind.Relative)
        };
        if (dictionaries.Count > 0) dictionaries[0] = palette;
        else dictionaries.Add(palette);
        foreach (Window window in Application.Current.Windows) ApplyTitleBar(window);
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var value = IsDark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(handle, 20, ref value, sizeof(int));
    }

    private static bool SystemPrefersDark()
    {
        var value = RegistryStore.ReadValue("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme");
        return value is int light && light == 0;
    }
}

public static class Dialogs
{
    public static bool Confirm(string title, string message, string? yes = null, string? no = null, bool danger = false) =>
        OnUi(() =>
        {
            var dialog = new DialogWindow(title, message, yes ?? Loc.T("common.yes"), no ?? Loc.T("common.no"), danger);
            dialog.Owner = ActiveWindow();
            return dialog.ShowDialog() == true;
        });

    public static void Info(string title, string message) =>
        OnUi(() =>
        {
            var dialog = new DialogWindow(title, message, Loc.T("common.ok"), null, false) { Owner = ActiveWindow() };
            dialog.ShowDialog();
            return true;
        });

    public static void Error(string message) => Info(Loc.T("common.error"), message);

    private static Window? ActiveWindow()
    {
        var windows = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).ToList();
        return windows.FirstOrDefault(w => w.IsActive) ?? windows.LastOrDefault();
    }

    private static T OnUi<T>(Func<T> action) =>
        Application.Current.Dispatcher.CheckAccess() ? action() : Application.Current.Dispatcher.Invoke(action);
}
