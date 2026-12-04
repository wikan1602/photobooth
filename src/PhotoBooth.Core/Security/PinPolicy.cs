namespace PhotoBooth.Core.Security;

/// <summary>Rules for the operator PIN: 4 to 8 digits. It guards the touchscreen, it is not a strong secret.</summary>
public static class PinPolicy
{
    public const int MinLength = 4;
    public const int MaxLength = 8;

    /// <summary>Returns a message for the operator when the PIN is not acceptable, or null when it is.</summary>
    public static string? Validate(string? pin)
    {
        if (string.IsNullOrEmpty(pin))
        {
            return "Enter a PIN.";
        }

        if (!pin.All(char.IsAsciiDigit))
        {
            return "The PIN may only contain digits.";
        }

        if (pin.Length < MinLength || pin.Length > MaxLength)
        {
            return $"The PIN must be {MinLength} to {MaxLength} digits.";
        }

        return null;
    }
}
