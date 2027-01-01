using System.Windows.Input;
using FrFrTweak.Core;

namespace FrFrTweak.ViewModels;

public sealed class AccountsViewModel
{
    public ICommand OpenCommand { get; } = new RelayCommand(p =>
        AppInfo.OpenUrl(p as string == "instagram" ? "https://www.instagram.com/xgaaw/" : "https://github.com/Frosi55"));
}
