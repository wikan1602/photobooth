using System.Windows;
using PhotoBooth.App.ViewModels;

namespace PhotoBooth.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
