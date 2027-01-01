using System.ComponentModel;
using System.Windows;
using FrFrTweak.Localization;
using FrFrTweak.Services;
using FrFrTweak.ViewModels;

namespace FrFrTweak.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = MainViewModel.Instance;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }
}

public partial class RunWindow : Window
{
    private readonly RunViewModel model;

    public RunWindow(RunViewModel model)
    {
        InitializeComponent();
        this.model = model;
        DataContext = model;
        model.CloseRequested += Close;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (model.Phase == "step")
        {
            model.StopCommand.Execute(null);
            e.Cancel = true;
            return;
        }

        if (model.IsBusy)
        {
            e.Cancel = true;
            return;
        }

        base.OnClosing(e);
    }
}

public partial class DialogWindow : Window
{
    public DialogWindow(string title, string message, string yes, string? no, bool danger)
    {
        InitializeComponent();
        FlowDirection = Loc.Instance.FlowDirection;
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        YesButton.Content = yes;
        if (danger) YesButton.Style = (Style)FindResource("Button.Danger");
        if (no is null) NoButton.Visibility = Visibility.Collapsed;
        else NoButton.Content = no;
        YesButton.Click += (_, _) => DialogResult = true;
        NoButton.Click += (_, _) => DialogResult = false;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }
}
