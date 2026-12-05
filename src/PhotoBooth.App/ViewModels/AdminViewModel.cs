using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Reports;
using PhotoBooth.Core.Security;
using PhotoBooth.Core.Session;
using PhotoBooth.Core.Templates;
using PhotoBooth.Infrastructure.Templates;

namespace PhotoBooth.App.ViewModels;

/// <summary>Admin dashboard behind the operator PIN: sales, sessions, templates and booth settings.</summary>
public sealed partial class AdminViewModel : ObservableObject
{
    private const int DailyDays = 14;
    private const int MonthlyMonths = 12;
    private const int RecentSessionCount = 50;

    /// <summary>An unattended dashboard locks itself, so a guest never finds it open.</summary>
    public static readonly TimeSpan AutoLockAfter = TimeSpan.FromMinutes(2);

    private readonly OperatorPinService _pins;
    private readonly ISessionStore _sessions;
    private readonly IBoothSettingsStore _settingsStore;
    private readonly ITemplatePreferencesStore _preferences;
    private readonly JsonTemplateRepository _templateFiles;
    private readonly SessionController _controller;
    private readonly TimeProvider _time;
    private ITimer? _idleTimer;
    private SynchronizationContext? _ui;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLogin), nameof(ShowDashboard))]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLogin), nameof(ShowDashboard))]
    private bool _isUnlocked;

    [ObservableProperty]
    private string _todayText = string.Empty;

    [ObservableProperty]
    private string _monthText = string.Empty;

    [ObservableProperty]
    private string _attentionText = string.Empty;

    [ObservableProperty]
    private string _templatesMessage = string.Empty;

    [ObservableProperty]
    private string _settingsMessage = string.Empty;

    // Settings form (text boxes, parsed on save).
    [ObservableProperty]
    private string _price = string.Empty;

    [ObservableProperty]
    private int _shotCount = 4;

    [ObservableProperty]
    private string _countdownSeconds = string.Empty;

    [ObservableProperty]
    private string _inactivitySeconds = string.Empty;

    [ObservableProperty]
    private string _thankYouSeconds = string.Empty;

    public AdminViewModel(
        OperatorPinService pins,
        ISessionStore sessions,
        IBoothSettingsStore settingsStore,
        ITemplatePreferencesStore preferences,
        JsonTemplateRepository templateFiles,
        SessionController controller,
        TimeProvider time)
    {
        _pins = pins;
        _sessions = sessions;
        _settingsStore = settingsStore;
        _preferences = preferences;
        _templateFiles = templateFiles;
        _controller = controller;
        _time = time;
        Pin = new PinPadViewModel(() => { });
        Pin.PropertyChanged += (_, _) => UnlockCommand.NotifyCanExecuteChanged();
    }

    public PinPadViewModel Pin { get; }

    public bool ShowLogin => IsOpen && !IsUnlocked;

    public bool ShowDashboard => IsOpen && IsUnlocked;

    public IReadOnlyList<int> ShotCountChoices { get; } = [3, 4];

    public string CurrencyCode => _controller.Settings.CurrencyCode;

    public ObservableCollection<ReportRowView> DailyRows { get; } = [];

    public ObservableCollection<ReportRowView> MonthlyRows { get; } = [];

    public ObservableCollection<SessionRowView> RecentSessions { get; } = [];

    public ObservableCollection<TemplateSettingsItem> Templates { get; } = [];

    /// <summary>Raised when the operator asks to quit the app (the only way out of kiosk mode besides Alt+F4).</summary>
    public event EventHandler? ExitRequested;

    /// <summary>Any touch, click or key while the admin view is open restarts the auto-lock timer.</summary>
    public void NotifyActivity()
    {
        if (IsOpen)
        {
            _idleTimer?.Change(AutoLockAfter, Timeout.InfiniteTimeSpan);
        }
    }

    [RelayCommand]
    private void Open()
    {
        Pin.Reset();
        IsUnlocked = false;
        IsOpen = true;

        _ui = SynchronizationContext.Current;
        _idleTimer?.Dispose();
        _idleTimer = _time.CreateTimer(_ => OnIdle(), null, AutoLockAfter, Timeout.InfiniteTimeSpan);
    }

    [RelayCommand]
    private void Close()
    {
        _idleTimer?.Dispose();
        _idleTimer = null;
        Pin.Reset();
        IsUnlocked = false;
        IsOpen = false;
    }

    [RelayCommand]
    private void ExitApp()
    {
        Close();
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnIdle()
    {
        if (_ui is { } ui)
        {
            ui.Post(_ => Close(), null);
        }
        else
        {
            Close();
        }
    }

    private bool CanUnlock() => Pin.HasMinimumLength;

    [RelayCommand(CanExecute = nameof(CanUnlock))]
    private async Task UnlockAsync()
    {
        var check = await _pins.VerifyAsync(Pin.Take());
        switch (check.Status)
        {
            case PinCheckStatus.Accepted:
                Pin.Reset();
                IsUnlocked = true;
                await RefreshAsync();
                break;
            case PinCheckStatus.Rejected:
                Pin.Message = $"Wrong PIN. {check.AttemptsLeft} {(check.AttemptsLeft == 1 ? "attempt" : "attempts")} left.";
                break;
            case PinCheckStatus.LockedOut:
                Pin.Message = $"Too many wrong PINs. Try again in {Math.Ceiling(check.RetryAfter.TotalSeconds):0} s.";
                break;
            default:
                Pin.Message = "No operator PIN is set yet.";
                break;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadReportsAsync();
        await LoadTemplatesAsync();
        LoadSettingsForm();
    }

    // ------------------------------------------------------------------ reports

    private async Task LoadReportsAsync()
    {
        var zone = _time.LocalTimeZone;
        var now = _time.GetUtcNow();
        var today = SalesReport.LocalDate(now, zone);
        var firstDay = today.AddDays(-(DailyDays - 1));
        var firstMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(-(MonthlyMonths - 1));

        var from = LocalMidnight(firstMonth < firstDay ? firstMonth : firstDay, zone);
        var records = await _sessions.GetStartedBetweenAsync(from, now.AddMinutes(1));

        var daily = SalesReport.Daily(records, zone, firstDay, today);
        var monthly = SalesReport.Monthly(records, zone, firstMonth, today);
        var todayRow = daily[^1];
        var monthRow = monthly[^1];

        TodayText = $"Today: {todayRow.Sessions} sessions, {todayRow.PaidSessions} paid, {Money(todayRow.RevenueMinor)}";
        MonthText = $"This month: {monthRow.Sessions} sessions, {monthRow.PaidSessions} paid, {Money(monthRow.RevenueMinor)}";
        var attention = records.Count(r => SalesReport.NeedsAttention(r.Summary));
        AttentionText = attention == 0
            ? string.Empty
            : $"{attention} paid session(s) did not print. See the Sessions tab (marked CHECK); the strip PNG is kept for a manual reprint.";

        Replace(DailyRows, daily.Reverse().Select(r => ReportRowView.From(r, r.PeriodStart.ToString("ddd dd MMM yyyy", CultureInfo.InvariantCulture), Money)));
        Replace(MonthlyRows, monthly.Reverse().Select(r => ReportRowView.From(r, r.PeriodStart.ToString("MMMM yyyy", CultureInfo.InvariantCulture), Money)));

        var recent = await _sessions.GetRecentAsync(RecentSessionCount);
        Replace(RecentSessions, recent.Select(r => SessionRowView.From(r, zone, Money)));
    }

    private string Money(long minor) => $"{minor.ToString("N0", CultureInfo.InvariantCulture)} {CurrencyCode}";

    private static DateTimeOffset LocalMidnight(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    // ------------------------------------------------------------------ templates

    private async Task LoadTemplatesAsync()
    {
        await _templateFiles.ReloadAsync();
        var templates = await _templateFiles.GetAllAsync();
        var preferences = (await _preferences.GetPreferencesAsync()).ToDictionary(p => p.TemplateId);

        Replace(Templates, templates
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => TemplateSettingsItem.From(t, preferences.GetValueOrDefault(t.Id))));
        TemplatesMessage = _templateFiles.LoadErrors.Count == 0
            ? string.Empty
            : "Skipped (broken): " + string.Join("; ", _templateFiles.LoadErrors);
    }

    [RelayCommand]
    private async Task SaveTemplatesAsync()
    {
        var preferences = Templates.Select(t => t.ToPreference()).ToList();
        try
        {
            await _preferences.SavePreferencesAsync(preferences);
        }
        catch (Exception ex)
        {
            TemplatesMessage = $"Not saved: {ex.Message}";
            return;
        }

        var shots = _controller.Settings.ShotCount;
        TemplatesMessage = Templates.Any(t => t.Enabled && t.SlotCount == shots)
            ? "Saved."
            : $"Saved, but no enabled template has {shots} photos: guests cannot finish a session.";
    }

    // ------------------------------------------------------------------ settings

    private void LoadSettingsForm()
    {
        var s = _controller.Settings;
        Price = s.PriceMinor.ToString(CultureInfo.InvariantCulture);
        ShotCount = s.ShotCount;
        CountdownSeconds = s.CountdownSeconds.ToString(CultureInfo.InvariantCulture);
        InactivitySeconds = s.InactivityTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        ThankYouSeconds = s.ThankYouSeconds.ToString(CultureInfo.InvariantCulture);
        SettingsMessage = string.Empty;
        OnPropertyChanged(nameof(CurrencyCode));
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (!long.TryParse(Price, NumberStyles.None, CultureInfo.InvariantCulture, out var price)
            || !int.TryParse(CountdownSeconds, NumberStyles.None, CultureInfo.InvariantCulture, out var countdown)
            || !int.TryParse(InactivitySeconds, NumberStyles.None, CultureInfo.InvariantCulture, out var inactivity)
            || !int.TryParse(ThankYouSeconds, NumberStyles.None, CultureInfo.InvariantCulture, out var thankYou))
        {
            SettingsMessage = "Use whole numbers only (the price without dots or commas).";
            return;
        }

        var settings = _controller.Settings with
        {
            PriceMinor = price,
            ShotCount = ShotCount,
            CountdownSeconds = countdown,
            InactivityTimeoutSeconds = inactivity,
            ThankYouSeconds = thankYou,
        };

        try
        {
            settings.Validate();
            await _settingsStore.SaveSettingsAsync(settings);
            _controller.ApplySettings(settings);
            SettingsMessage = "Saved. The new settings apply from the next session.";
        }
        catch (ArgumentException ex)
        {
            SettingsMessage = $"Not saved: {ex.Message} (countdown 0-10 s, timeouts above 0).";
        }
        catch (Exception ex)
        {
            SettingsMessage = $"Not saved: {ex.Message}";
        }
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}

/// <summary>A report row as the grid shows it (the property names are the column headers).</summary>
public sealed record ReportRowView(string Period, int Sessions, int Paid, int Printed, string Revenue, int NotPrinted)
{
    public static ReportRowView From(ReportRow r, string period, Func<long, string> money) =>
        new(period, r.Sessions, r.PaidSessions, r.Printed, money(r.RevenueMinor), r.NeedsAttention);
}

public sealed record SessionRowView(string Started, string Outcome, string Paid, string Amount, string Template, string Check, string Strip)
{
    public static SessionRowView From(SessionRecord r, TimeZoneInfo zone, Func<long, string> money)
    {
        var s = r.Summary;
        return new SessionRowView(
            TimeZoneInfo.ConvertTime(s.StartedAt, zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            s.Outcome.ToString(),
            s.Paid ? "yes" : "no",
            s.Paid ? money(s.AmountMinor) : "-",
            s.Selection is { } sel ? $"{sel.TemplateId} / {sel.Filter}" : "-",
            SalesReport.NeedsAttention(s) ? "CHECK" : string.Empty,
            r.StripPath ?? string.Empty);
    }
}

/// <summary>One template on the admin Templates tab.</summary>
public sealed partial class TemplateSettingsItem : ObservableObject
{
    [ObservableProperty]
    private bool _enabled = true;

    [ObservableProperty]
    private bool _isDefault;

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required int SlotCount { get; init; }

    public string Caption => $"{SlotCount} photos ({Id})";

    public ObservableCollection<TextLineItem> Lines { get; } = [];

    public static TemplateSettingsItem From(StripTemplate template, TemplatePreference? preference)
    {
        var item = new TemplateSettingsItem
        {
            Id = template.Id,
            Name = template.Name,
            SlotCount = template.SlotCount,
            Enabled = preference?.Enabled ?? true,
            IsDefault = preference?.IsDefault ?? false,
        };

        for (var i = 0; i < template.TextLines.Count; i++)
        {
            var original = template.TextLines[i].Text;
            var overridden = preference is not null && i < preference.TextOverrides.Count ? preference.TextOverrides[i] : null;
            item.Lines.Add(new TextLineItem(original) { Text = overridden ?? original });
        }

        return item;
    }

    /// <summary>Only text that differs from the template file is stored.</summary>
    public TemplatePreference ToPreference() => new(
        Id, Enabled, IsDefault, Lines.Select(l => l.Text == l.Original ? null : l.Text).ToList());
}

public sealed partial class TextLineItem(string original) : ObservableObject
{
    [ObservableProperty]
    private string _text = original;

    public string Original { get; } = original;
}
