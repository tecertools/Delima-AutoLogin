using System.Windows;
using Wpf.Ui.Controls;

namespace Delima.Launcher;

/// <summary>
/// Interaction logic for MainWindow.xaml.
/// </summary>
public partial class MainWindow : FluentWindow
{
    public MainWindow()
    {
        InitializeComponent();

        if (AppTitleBar != null)
        {
            AppTitleBar.Visibility = Visibility.Visible;
        }
    }
}
