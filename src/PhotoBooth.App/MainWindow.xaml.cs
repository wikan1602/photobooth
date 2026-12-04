using System.Windows;
using System.Windows.Input;
using PhotoBooth.App.ViewModels;

namespace PhotoBooth.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    /// <summary>A hardware keyboard works on the PIN pad too; the on-screen keys remain the touch path.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!_viewModel.ShowPinPad)
        {
            return;
        }

        var digit = e.Key switch
        {
            >= Key.D0 and <= Key.D9 => (char)('0' + (e.Key - Key.D0)),
            >= Key.NumPad0 and <= Key.NumPad9 => (char)('0' + (e.Key - Key.NumPad0)),
            _ => (char?)null,
        };

        if (digit is { } d)
        {
            _viewModel.Pin.AddDigitCommand.Execute(d.ToString());
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            _viewModel.Pin.BackspaceCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (_viewModel.SubmitPinCommand.CanExecute(null))
            {
                _viewModel.SubmitPinCommand.Execute(null);
            }

            e.Handled = true;
        }
    }
}
