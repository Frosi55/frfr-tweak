using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FrFrTweak.Localization;
using FrFrTweak.Services;
using FrFrTweak.ViewModels;
using FrFrTweak.Views;

namespace FrFrTweak;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        var settings = SettingsService.Current;
        var language = string.IsNullOrEmpty(settings.Language)
            ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en"
            : settings.Language;
        Loc.Instance.SetLanguage(language);
        ThemeManager.Apply(settings.Theme);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        var captureIndex = Array.IndexOf(e.Args, "--capture");
        if (captureIndex >= 0 && captureIndex + 1 < e.Args.Length) _ = CaptureAsync(window, e.Args[captureIndex + 1]);
        else _ = MainViewModel.Instance.Update.CheckAsync(false);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Dialogs.Error(e.Exception.Message);
        e.Handled = true;
    }

    private async Task CaptureAsync(Window window, string folder)
    {
        Directory.CreateDirectory(folder);
        var main = MainViewModel.Instance;
        main.IsAdmin = true;
        window.IsHitTestVisible = false;
        var savedTheme = SettingsService.Current.Theme;
        var visited = new HashSet<string>();
        string[] pages = ["home", "tweaks", "games", "network", "cleanup", "disk", "history", "settings", "accounts"];
        var pinged = false;
        foreach (var theme in new[] { "light", "dark" })
        {
            SettingsService.Current.Theme = theme;
            ThemeManager.Apply(theme);
            main.Settings.Reload();
            foreach (var language in new[] { "en", "ar" })
            {
                Loc.Instance.SetLanguage(language);
                foreach (var page in pages)
                {
                    main.Page = page;
                    if (page == "network" && !pinged)
                    {
                        pinged = true;
                        main.Network.TestCommand.Execute(null);
                        await Task.Delay(5000);
                    }

                    await Task.Delay(!visited.Add(page) ? 900 : page is "cleanup" or "disk" or "games" ? 6000 : 2000);
                    Save(window, Path.Combine(folder, $"{page}-{theme}-{language}.png"));
                }

                var run = new RunWindow(new RunViewModel(Loc.T("tweaks.runHeading"), Tweaks.TweakCatalog.All.Take(3).ToList())) { Owner = window };
                run.Show();
                await Task.Delay(1500);
                Save(run, Path.Combine(folder, $"run-{theme}-{language}.png"));
                run.Close();
            }
        }

        SettingsService.Current.Theme = savedTheme;
        Shutdown();
    }

    private static void Save(Window window, string path)
    {
        if (window.Content is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap(
            (int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var bounds = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle((Brush)Current.Resources["Brush.Background"], null, bounds);
            if (window.FlowDirection == FlowDirection.RightToLeft)
                context.PushTransform(new MatrixTransform(-1, 0, 0, 1, root.ActualWidth, 0));
            context.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, bounds);
        }

        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
