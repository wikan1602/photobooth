using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoBooth.Core.Security;

namespace PhotoBooth.App.ViewModels;

/// <summary>The on-screen number pad used for the operator PIN. The digits are never shown or logged.</summary>
public sealed partial class PinPadViewModel : ObservableObject
{
    private readonly Action _onActivity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Dots), nameof(HasMinimumLength))]
    private string _digits = string.Empty;

    /// <summary>A short line under the dots, for example "Wrong PIN. 3 attempts left."</summary>
    [ObservableProperty]
    private string _message = string.Empty;

    public PinPadViewModel(Action onActivity)
    {
        _onActivity = onActivity;
    }

    /// <summary>One dot per digit typed, plus empty circles up to the shortest allowed PIN.</summary>
    public string Dots
    {
        get
        {
            var shown = Math.Max(Digits.Length, PinPolicy.MinLength);
            return string.Join(' ', Enumerable.Range(0, shown).Select(i => i < Digits.Length ? "●" : "○"));
        }
    }

    public bool HasMinimumLength => Digits.Length >= PinPolicy.MinLength;

    [RelayCommand]
    private void AddDigit(string? digit)
    {
        _onActivity();
        if (digit is { Length: 1 } && char.IsAsciiDigit(digit[0]) && Digits.Length < PinPolicy.MaxLength)
        {
            Message = string.Empty;
            Digits += digit;
        }
    }

    [RelayCommand]
    private void Backspace()
    {
        _onActivity();
        if (Digits.Length > 0)
        {
            Digits = Digits[..^1];
        }
    }

    [RelayCommand]
    private void Clear()
    {
        _onActivity();
        Digits = string.Empty;
        Message = string.Empty;
    }

    /// <summary>Returns what was typed and empties the pad, so a wrong PIN has to be typed again.</summary>
    public string Take()
    {
        var pin = Digits;
        Digits = string.Empty;
        return pin;
    }

    public void Reset()
    {
        Digits = string.Empty;
        Message = string.Empty;
    }
}
