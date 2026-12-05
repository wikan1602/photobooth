using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoBooth.App.Imaging;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Security;
using PhotoBooth.Core.Session;
using PhotoBooth.Core.Templates;
using PhotoBooth.Infrastructure.Fakes;
using PhotoBooth.Infrastructure.Printing;

namespace PhotoBooth.App.ViewModels;

/// <summary>Where the one-time operator PIN setup stands. Guests can only start a session once it is <see cref="Done"/>.</summary>
public enum PinSetupPhase
{
    Checking,
    Choose,
    Confirm,
    Done,
    Failed,
}

/// <summary>
/// Booth screen: preview, countdown, review/retake (M2), template + filter choice and strip preview (M3),
/// PIN payment and printing (M4), plus developer tools for simulating failures. Kiosk polish follows in M6.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly SessionController _controller;
    private readonly ICameraProvider _camera;
    private readonly ITemplateRepository _templates;
    private readonly OperatorPinService _pins;
    private readonly FakeCameraProvider? _fakeCamera;
    private readonly FakePrinterService? _fakePrinter;
    private readonly ITemplatePreferencesStore _preferences;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private int _previewPending;
    private string _firstPin = string.Empty;
    private string _setupError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(IsAwaitingPayment), nameof(IsCapturing), nameof(IsReview), nameof(IsChoosing), nameof(IsPreview), nameof(ShowShotRow), nameof(ShowStageMessage), nameof(ShowCancel), nameof(StatusText), nameof(StageMessage), nameof(ShowPinPad), nameof(ShowStart), nameof(PinTitle), nameof(PinHint), nameof(PinSubmitText))]
    private SessionState _state = SessionState.Idle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSettingUpPin), nameof(ShowPinPad), nameof(ShowStageMessage), nameof(ShowStart), nameof(PinTitle), nameof(PinHint), nameof(PinSubmitText), nameof(StatusText), nameof(StageMessage))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private PinSetupPhase _setupPhase = PinSetupPhase.Checking;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitPinCommand))]
    private bool _isSubmittingPin;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCountdown))]
    private string _countdownText = string.Empty;

    [ObservableProperty]
    private BitmapSource? _previewImage;

    [ObservableProperty]
    private string _outcomeText = "Last outcome: -";

    [ObservableProperty]
    private string _lastNotice = string.Empty;

    [ObservableProperty]
    private bool _printerFails;

    [ObservableProperty]
    private bool _cameraFailsOnCapture;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SelectCommand))]
    private TemplateOption? _selectedTemplate;

    [ObservableProperty]
    private FilterOption _selectedFilterOption = FilterOption.All[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoTemplates))]
    private string _noTemplatesMessage = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SelectCommand))]
    private bool _isRendering;

    [ObservableProperty]
    private BitmapSource? _stripImage;

    [ObservableProperty]
    private string _selectionSummary = string.Empty;

    public MainViewModel(
        SessionController controller,
        ICameraProvider camera,
        ITemplateRepository templates,
        ITemplatePreferencesStore preferences,
        IPrinterService printer,
        OperatorPinService pins,
        AdminViewModel admin,
        StartupOptions startup,
        FakeCameraProvider? fakeCamera = null,
        FakePrinterService? fakePrinter = null)
    {
        _controller = controller;
        _camera = camera;
        _templates = templates;
        _pins = pins;
        _fakeCamera = fakeCamera;
        _fakePrinter = fakePrinter;
        _preferences = preferences;
        Admin = admin;
        Pin = new PinPadViewModel(() => _controller.NotifyActivity());
        Pin.PropertyChanged += (_, _) => SubmitPinCommand.NotifyCanExecuteChanged();
        ShowDeveloperInfo = !startup.Kiosk;
        CameraModeText = fakeCamera is not null
            ? "Camera: fake test pattern (--fake)"
            : $"Camera: webcam index {startup.CameraIndex} (change with --camera-index N)";
        PrinterModeText = printer is SystemPrinterService system
            ? $"Printer: {system.Description}"
            : "Printer: fake, nothing is printed (--fake)";

        _controller.StateChanged += (_, e) => Post(() => OnStateChanged(e));
        _controller.CountdownTick += (_, seconds) => Post(() =>
            CountdownText = seconds > 0 ? seconds.ToString(CultureInfo.InvariantCulture) : "Smile!");
        _controller.ShotCaptured += OnShotCaptured;
        _controller.SessionEnded += (_, s) => Post(() =>
        {
            OutcomeText = $"Last outcome: {s.Outcome} (paid: {s.Paid}, shots: {s.ShotsTaken})";
            LastNotice = NoticeFor(s.Outcome);
            Append($"Session ended: {s.Outcome}, paid={s.Paid}, amount={s.AmountMinor} {s.CurrencyCode}");
        });
        _camera.PreviewFrame += OnPreviewFrame;
        _ = InitializePinAsync();
    }

    public string CameraModeText { get; }

    /// <summary>Device lines and the developer panel are for the operator's desk, not for a kiosk screen.</summary>
    public bool ShowDeveloperInfo { get; }

    public string PrinterModeText { get; }

    public PinPadViewModel Pin { get; }

    public AdminViewModel Admin { get; }

    public bool HasFakeCamera => _fakeCamera is not null;

    public bool HasFakePrinter => _fakePrinter is not null;

    public ObservableCollection<string> Events { get; } = [];

    public ObservableCollection<ShotSlotViewModel> Slots { get; } = [];

    public ObservableCollection<TemplateOption> Templates { get; } = [];

    public IReadOnlyList<FilterOption> FilterOptions => FilterOption.All;

    public bool HasNoTemplates => !string.IsNullOrEmpty(NoTemplatesMessage);

    public bool IsIdle => State == SessionState.Idle;

    public bool IsAwaitingPayment => State == SessionState.AwaitingPayment;

    public bool IsCapturing => State == SessionState.Capturing;

    public bool IsReview => State == SessionState.Review;

    public bool IsChoosing => State == SessionState.ChooseTemplateAndFilter;

    public bool IsPreview => State == SessionState.Preview;

    /// <summary>The row of small shots only matters while capturing and reviewing; later screens need the room.</summary>
    public bool ShowShotRow => State is SessionState.Capturing or SessionState.Review;

    /// <summary>Guests may cancel on any screen except while printing or on the thank-you screen.</summary>
    public bool ShowCancel => State is not (SessionState.Idle or SessionState.Printing or SessionState.ThankYou);

    public bool HasCountdown => !string.IsNullOrEmpty(CountdownText);

    /// <summary>The plain text panel is used by every screen that has no dedicated layout.</summary>
    public bool ShowStageMessage => !(IsCapturing || IsChoosing || IsPreview || ShowPinPad);

    public bool IsSettingUpPin => SetupPhase is PinSetupPhase.Choose or PinSetupPhase.Confirm;

    /// <summary>The PIN pad serves two screens: the one-time PIN setup and the payment confirmation.</summary>
    public bool ShowPinPad => IsAwaitingPayment || (IsIdle && IsSettingUpPin);

    public bool ShowStart => IsIdle && SetupPhase == PinSetupPhase.Done;

    public string PinTitle => IsAwaitingPayment
        ? $"Please pay {PriceText}"
        : SetupPhase == PinSetupPhase.Confirm ? "Repeat the PIN" : "Set the operator PIN";

    public string PinHint => IsAwaitingPayment
        ? "Attendant: enter your PIN once the payment is received."
        : SetupPhase == PinSetupPhase.Confirm
            ? "Enter the same PIN again."
            : $"{PinPolicy.MinLength} to {PinPolicy.MaxLength} digits. It confirms every payment, so keep it private.";

    public string PinSubmitText => IsAwaitingPayment
        ? "Confirm payment"
        : SetupPhase == PinSetupPhase.Confirm ? "Save PIN" : "Next";

    public string PriceText => $"{_controller.Settings.PriceMinor.ToString("N0", CultureInfo.InvariantCulture)} {_controller.Settings.CurrencyCode}";

    public string StatusText => State switch
    {
        SessionState.Idle => SetupPhase switch
        {
            PinSetupPhase.Done => "Ready for the next guest",
            PinSetupPhase.Failed => "The operator PIN needs attention",
            PinSetupPhase.Checking => "Starting...",
            _ => "First start: set up the booth",
        },
        SessionState.AwaitingPayment => $"Please pay {PriceText}",
        SessionState.Capturing => "Look at the camera!",
        SessionState.Review => "Happy with your photos?",
        SessionState.ChooseTemplateAndFilter => "Choose a template and filter",
        SessionState.Preview => "Preview",
        SessionState.Printing => "Printing...",
        SessionState.ThankYou => "Thank you!",
        _ => string.Empty,
    };

    public string StageMessage => State switch
    {
        SessionState.Idle => SetupPhase switch
        {
            PinSetupPhase.Failed => _setupError,
            PinSetupPhase.Checking => "Starting...",
            _ => string.IsNullOrEmpty(LastNotice) ? "Touch Start to take your photos" : LastNotice,
        },
        SessionState.AwaitingPayment => $"Waiting for payment confirmation ({PriceText})",
        SessionState.Review => "Retake any photo, or continue.",
        SessionState.Printing => "Sending your strip to the printer...",
        SessionState.ThankYou => "Thank you!",
        _ => string.Empty,
    };

    partial void OnLastNoticeChanged(string value) => OnPropertyChanged(nameof(StageMessage));

    // Choosing something counts as a guest touch, so a guest who is still deciding is not timed out.
    partial void OnSelectedTemplateChanged(TemplateOption? value) => _controller.NotifyActivity();

    partial void OnSelectedFilterOptionChanged(FilterOption value) => _controller.NotifyActivity();

    partial void OnPrinterFailsChanged(bool value)
    {
        if (_fakePrinter is not null)
        {
            _fakePrinter.FailAlways = value;
        }
    }

    partial void OnCameraFailsOnCaptureChanged(bool value)
    {
        if (_fakeCamera is not null)
        {
            _fakeCamera.FailOnCapture = value;
        }
    }

    // ------------------------------------------------------------------ operator PIN

    /// <summary>Decides whether this is the first run (no PIN yet) or a damaged PIN file needs the operator's attention.</summary>
    private async Task InitializePinAsync()
    {
        try
        {
            SetupPhase = await _pins.IsConfiguredAsync() ? PinSetupPhase.Done : PinSetupPhase.Choose;
        }
        catch (Exception ex)
        {
            _setupError = $"{ex.Message} Please ask the operator.";
            SetupPhase = PinSetupPhase.Failed;
            Append($"Operator PIN could not be loaded: {ex.Message}");
        }
    }

    private bool CanSubmitPin() => Pin.HasMinimumLength && !IsSubmittingPin;

    /// <summary>One button for both PIN screens: it saves the new PIN on first run and confirms the payment otherwise.</summary>
    [RelayCommand(CanExecute = nameof(CanSubmitPin))]
    private async Task SubmitPinAsync()
    {
        var pin = Pin.Take();
        IsSubmittingPin = true;
        try
        {
            if (IsSettingUpPin)
            {
                await SubmitSetupPinAsync(pin);
            }
            else if (IsAwaitingPayment)
            {
                await SubmitPaymentPinAsync(pin);
            }
        }
        finally
        {
            IsSubmittingPin = false;
        }
    }

    private async Task SubmitSetupPinAsync(string pin)
    {
        if (SetupPhase == PinSetupPhase.Choose)
        {
            if (PinPolicy.Validate(pin) is { } problem)
            {
                Pin.Message = problem;
                return;
            }

            _firstPin = pin;
            Pin.Message = string.Empty;
            SetupPhase = PinSetupPhase.Confirm;
            return;
        }

        var expected = _firstPin;
        _firstPin = string.Empty;
        if (!string.Equals(pin, expected, StringComparison.Ordinal))
        {
            Pin.Message = "The two PINs do not match. Start again.";
            SetupPhase = PinSetupPhase.Choose;
            return;
        }

        try
        {
            await _pins.SetInitialPinAsync(pin);
            Pin.Reset();
            SetupPhase = PinSetupPhase.Done;
            Append("Operator PIN saved");
        }
        catch (Exception ex)
        {
            Pin.Message = "The PIN could not be saved. Check the log and try again.";
            SetupPhase = PinSetupPhase.Choose;
            Append($"Saving the operator PIN failed: {ex.Message}");
        }
    }

    private async Task SubmitPaymentPinAsync(string pin)
    {
        // On success the controller also runs the whole capture sequence before it returns.
        var result = await _controller.ConfirmPaymentAsync(pin);
        if (result.Status != PaymentStatus.Confirmed)
        {
            Pin.Message = result.Message ?? "The payment was not confirmed.";
        }

        Append($"Payment: {result.Status}{(result.Message is null ? string.Empty : $" ({result.Message})")}");
    }

    // ------------------------------------------------------------------ guest commands

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        LastNotice = string.Empty;
        Pin.Reset();
        if (!await _controller.StartSessionAsync())
        {
            Append("Start rejected (a session is already running or the payment request failed)");
        }
    }

    private bool CanStart() => SetupPhase == PinSetupPhase.Done;

    [RelayCommand]
    private async Task RetakeAllAsync()
    {
        if (!await _controller.RetakeAsync())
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
    private void Cancel()
    {
        if (!_controller.Cancel())
        {
            Append("Cancel rejected in this state");
        }
    }

    /// <summary>Renders the strip with the chosen template and filter; the controller then moves to Preview.</summary>
    [RelayCommand(CanExecute = nameof(CanSelect))]
    private async Task SelectAsync()
    {
        if (SelectedTemplate is not { } template)
        {
            return;
        }

        var filter = SelectedFilterOption;
        SelectionSummary = $"{template.Name} - {filter.Name}";
        IsRendering = true;
        try
        {
            if (!await _controller.SelectAsync(new StripSelection(template.Id, filter.Value)))
            {
                Append("The preview was not created (see outcome)");
            }
        }
        finally
        {
            IsRendering = false;
        }
    }

    private bool CanSelect() => SelectedTemplate is not null && !IsRendering;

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

    // ------------------------------------------------------------------ developer tools

    [RelayCommand(CanExecute = nameof(HasFakeCamera))]
    private void SimulateCameraDisconnect() => _fakeCamera?.SimulateDisconnect();

    [RelayCommand]
    private void SimulateUnhandledError() => throw new InvalidOperationException("Simulated unhandled exception from a button handler.");

    // ------------------------------------------------------------------ controller events

    private void OnStateChanged(StateChangedEventArgs e)
    {
        State = e.To;
        CountdownText = string.Empty;
        if (e.To == SessionState.AwaitingPayment || e.From == SessionState.AwaitingPayment)
        {
            Pin.Reset(); // a PIN typed for one guest is never kept for the next
        }

        Append($"{e.From} -> {e.To} ({e.Trigger}){(e.Outcome is { } o ? $" outcome={o}" : string.Empty)}");

        if (e.From == SessionState.Idle)
        {
            Slots.Clear();
        }
        else if (e.To == SessionState.Capturing && e.From == SessionState.AwaitingPayment)
        {
            Slots.Clear();
            for (var i = 0; i < _controller.Settings.ShotCount; i++)
            {
                Slots.Add(new ShotSlotViewModel(i, RetakeShotAsync));
            }
        }
        else if (e.To == SessionState.Idle)
        {
            Slots.Clear();
        }

        if (e.To != SessionState.Capturing)
        {
            PreviewImage = null;
        }

        if (e.To == SessionState.ChooseTemplateAndFilter)
        {
            _ = LoadTemplatesAsync();
        }

        if (e.To == SessionState.Preview && _controller.PreviewStrip is { } strip)
        {
            StripImage = ImageConversion.ToBitmapSource(strip);
        }
        else if (e.To != SessionState.Preview)
        {
            StripImage = null;
        }
    }

    /// <summary>Lists the templates that fit this booth's number of shots, keeping the guest's earlier pick if any.</summary>
    private async Task LoadTemplatesAsync()
    {
        try
        {
            var previousId = SelectedTemplate?.Id;
            var shotCount = _controller.Settings.ShotCount;
            var all = await _templates.GetAllAsync();
            var preferences = await _preferences.GetPreferencesAsync();
            var fitting = TemplatePreferences.ForGuests(all, preferences, shotCount)
                .Select(t => new TemplateOption(t.Id, t.Name, t.SlotCount))
                .ToList();

            Templates.Clear();
            foreach (var option in fitting)
            {
                Templates.Add(option);
            }

            SelectedTemplate = fitting.FirstOrDefault(t => t.Id == previousId) ?? fitting.FirstOrDefault();
            NoTemplatesMessage = fitting.Count == 0
                ? $"No template is available for {shotCount} photos. Please ask the operator."
                : string.Empty;
        }
        catch (Exception ex)
        {
            Append($"Could not load the templates: {ex.Message}");
            NoTemplatesMessage = "The templates could not be loaded. Please ask the operator.";
        }
    }

    private void OnShotCaptured(object? sender, ShotCapturedEventArgs e)
    {
        var bitmap = ImageConversion.ToBitmapSource(e.Image);
        Post(() =>
        {
            if (e.Index < Slots.Count)
            {
                Slots[e.Index].Image = bitmap;
            }

            Append($"Shot {e.Index + 1} captured ({e.Image.Width}x{e.Image.Height})");
        });
    }

    private void OnPreviewFrame(object? sender, ImageData frame)
    {
        // Drop frames while the UI is still busy with the previous one, so the queue never grows.
        if (Interlocked.Exchange(ref _previewPending, 1) == 1)
        {
            return;
        }

        BitmapSource bitmap;
        try
        {
            bitmap = ImageConversion.ToBitmapSource(frame);
        }
        catch
        {
            Interlocked.Exchange(ref _previewPending, 0);
            throw;
        }

        Post(() =>
        {
            if (State == SessionState.Capturing)
            {
                PreviewImage = bitmap;
            }

            Interlocked.Exchange(ref _previewPending, 0);
        });
    }

    private async Task RetakeShotAsync(int index)
    {
        if (!await _controller.RetakeAsync([index]))
        {
            Append("Retake rejected");
        }
    }

    private static string NoticeFor(SessionOutcome outcome) => outcome switch
    {
        SessionOutcome.Completed or SessionOutcome.Cancelled => string.Empty,
        SessionOutcome.InactivityTimeout => "Session timed out. Touch Start to try again.",
        SessionOutcome.CameraDisconnected => "Sorry, the camera had a problem. Please ask the operator.",
        SessionOutcome.PrinterError => "Sorry, printing failed. Please ask the operator.",
        _ => "Sorry, something went wrong. Please try again.",
    };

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
