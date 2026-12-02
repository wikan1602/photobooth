using System.Globalization;

namespace PhotoBooth.Core.Templates;

public readonly record struct ArgbColor(byte A, byte R, byte G, byte B);

/// <summary>Parses the colour strings used in template files: #RGB, #RRGGBB and #AARRGGBB.</summary>
public static class ColorParser
{
    public static bool TryParse(string? text, out ArgbColor color)
    {
        color = default;
        if (string.IsNullOrEmpty(text) || text[0] != '#')
        {
            return false;
        }

        var hex = text.AsSpan(1);
        foreach (var c in hex)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        switch (hex.Length)
        {
            case 3:
                color = new ArgbColor(255, Nibble(hex[0]), Nibble(hex[1]), Nibble(hex[2]));
                return true;
            case 6:
                color = new ArgbColor(255, Byte(hex[..2]), Byte(hex[2..4]), Byte(hex[4..6]));
                return true;
            case 8:
                color = new ArgbColor(Byte(hex[..2]), Byte(hex[2..4]), Byte(hex[4..6]), Byte(hex[6..8]));
                return true;
            default:
                return false;
        }
    }

    public static ArgbColor Parse(string text) =>
        TryParse(text, out var color) ? color : throw new FormatException($"'{text}' is not a valid colour (#RGB, #RRGGBB or #AARRGGBB).");

    private static byte Nibble(char c)
    {
        var v = byte.Parse(c.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (byte)(v * 17);
    }

    private static byte Byte(ReadOnlySpan<char> pair) => byte.Parse(pair, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
