using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        DataContext = new SettingsViewModel();
    }
}
