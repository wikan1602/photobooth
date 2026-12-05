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

        viewModel.Admin.ExitRequested += (_, _) => Close();

        if (!viewModel.ShowDeveloperInfo)
        {
            // Kiosk: borderless fullscreen on top, booth only.
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            Topmost = true;
            DevGapColumn.Width = new GridLength(0);
            DevToolsColumn.Width = new GridLength(0);
        }
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        _viewModel.Admin.NotifyActivity();
    }

    protected override void OnPreviewTouchDown(TouchEventArgs e)
    {
        base.OnPreviewTouchDown(e);
        _viewModel.Admin.NotifyActivity();
    }

    /// <summary>A hardware keyboard works on the PIN pad too; the on-screen keys remain the touch path.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        _viewModel.Admin.NotifyActivity();

        // The admin login pad wins while it is shown; the dashboard's text boxes get their keys normally.
        var admin = _viewModel.Admin;
        PinPadViewModel pad;
        ICommand submit;
        if (admin.ShowLogin)
        {
            (pad, submit) = (admin.Pin, admin.UnlockCommand);
        }
        else if (!admin.IsOpen && _viewModel.ShowPinPad)
        {
            (pad, submit) = (_viewModel.Pin, _viewModel.SubmitPinCommand);
        }
        else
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
            pad.AddDigitCommand.Execute(d.ToString());
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            pad.BackspaceCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (submit.CanExecute(null))
            {
                submit.Execute(null);
            }

            e.Handled = true;
        }
    }
}
