using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Session;
using PhotoBooth.Infrastructure.Fakes;

namespace PhotoBooth.App.ViewModels;

/// <summary>M1 harness: exercises the session controller against fake devices. Replaced by real screens in M2+.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly SessionController _controller;
    private readonly FakeCameraProvider _camera;
    private readonly FakePrinterService _printer;
    private readonly MockPaymentProvider _payment;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    [ObservableProperty]
    private string _stateText = nameof(SessionState.Idle);

    [ObservableProperty]
    private string _countdownText = string.Empty;

    [ObservableProperty]
    private string _shotsText = "Shots: 0";

    [ObservableProperty]
    private string _outcomeText = "Last outcome: -";

    [ObservableProperty]
    private bool _printerFails;

    [ObservableProperty]
    private bool _cameraFailsOnCapture;

    [ObservableProperty]
    private bool _declinePayment;

    [ObservableProperty]
    private FilterType _selectedFilter = FilterType.None;

    public MainViewModel(
        SessionController controller,
        FakeCameraProvider camera,
        FakePrinterService printer,
        MockPaymentProvider payment)
    {
        _controller = controller;
        _camera = camera;
        _printer = printer;
        _payment = payment;

        _controller.StateChanged += (_, e) => Post(() =>
        {
            StateText = e.To.ToString();
            CountdownText = string.Empty;
            Append($"{e.From} -> {e.To} ({e.Trigger}){(e.Outcome is { } o ? $" outcome={o}" : string.Empty)}");
        });
        _controller.CountdownTick += (_, seconds) => Post(() => CountdownText = seconds > 0 ? seconds.ToString(CultureInfo.InvariantCulture) : "Smile!");
        _controller.ShotCaptured += (_, e) => Post(() =>
        {
            ShotsText = $"Shots: {_controller.Shots.Count(s => s is not null)}";
            Append($"Shot {e.Index + 1} captured");
        });
        _controller.SessionEnded += (_, s) => Post(() =>
        {
            OutcomeText = $"Last outcome: {s.Outcome} (paid: {s.Paid}, shots: {s.ShotsTaken})";
            Append($"Session ended: {s.Outcome}, paid={s.Paid}, amount={s.AmountMinor} {s.CurrencyCode}");
        });
    }

    public ObservableCollection<string> Events { get; } = [];

    public IReadOnlyList<FilterType> Filters { get; } = Enum.GetValues<FilterType>();

    partial void OnPrinterFailsChanged(bool value) => _printer.FailAlways = value;

    partial void OnCameraFailsOnCaptureChanged(bool value) => _camera.FailOnCapture = value;

    partial void OnDeclinePaymentChanged(bool value) => _payment.Decline = value;

    [RelayCommand]
    private async Task StartAsync()
    {
        if (!await _controller.StartSessionAsync())
        {
            Append("Start rejected (a session is already running or payment request failed)");
        }
    }

    [RelayCommand]
    private async Task ConfirmPaymentAsync()
    {
        var result = await _controller.ConfirmPaymentAsync(confirmation: null);
        Append($"Payment: {result.Status}{(result.Message is null ? string.Empty : $" ({result.Message})")}");
    }

    [RelayCommand]
    private async Task RetakeAllAsync()
    {
        if (!await _controller.RetakeAsync())
        {
            Append("Retake rejected");
        }
    }

    [RelayCommand]
    private async Task RetakeShotAsync(object? index)
    {
        var i = int.Parse(index?.ToString() ?? "0", CultureInfo.InvariantCulture);
        if (!await _controller.RetakeAsync([i]))
        {
            Append("Retake rejected");
        }
    }

    [RelayCommand]
    private void AcceptReview()
    {
        if (!_controller.AcceptReview())
        {
            Append("Accept rejected in this state");
        }
    }

    [RelayCommand]
    private async Task SelectAsync()
    {
        if (!await _controller.SelectAsync(new StripSelection("classic", SelectedFilter)))
        {
            Append("Select rejected in this state");
        }
    }

    [RelayCommand]
    private void BackToSelection()
    {
        if (!_controller.BackToSelection())
        {
            Append("Back rejected in this state");
        }
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        if (!await _controller.PrintAsync())
        {
            Append("Print did not complete (see outcome)");
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!_controller.Cancel())
        {
            Append("Cancel rejected in this state");
        }
    }

    [RelayCommand]
    private void SimulateCameraDisconnect() => _camera.SimulateDisconnect();

    [RelayCommand]
    private void SimulateUnhandledError() => throw new InvalidOperationException("Simulated unhandled exception from a button handler.");

    private void Append(string message)
    {
        Post(() =>
        {
            Events.Insert(0, $"{DateTime.Now:HH:mm:ss.fff}  {message}");
            while (Events.Count > 200)
            {
                Events.RemoveAt(Events.Count - 1);
            }
        });
    }

    private void Post(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui)
        {
            action();
        }
        else
        {
            _ui.Post(_ => action(), null);
        }
    }
}
