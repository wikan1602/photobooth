using System.Buffers.Binary;

namespace PhotoBooth.Infrastructure.Rendering;

/// <summary>Reads and writes the physical-size (pHYs) chunk of a PNG so a strip is self-describing at 300 DPI.</summary>
public static class PngMetadata
{
    private const double InchesPerMetre = 39.37007874015748;
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Returns a copy of the PNG with its pixel density set to <paramref name="dpi"/> in both directions.</summary>
    public static byte[] WithDpi(byte[] png, int dpi)
    {
        if (dpi <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dpi));
        }

        var chunks = ReadChunks(png);
        var pixelsPerMetre = (uint)Math.Round(dpi * InchesPerMetre);

        var data = new byte[9];
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(0, 4), pixelsPerMetre);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4, 4), pixelsPerMetre);
        data[8] = 1; // unit: metre

        using var output = new MemoryStream(png.Length + 21);
        output.Write(Signature);
        foreach (var chunk in chunks.Where(c => c.Type != "pHYs"))
        {
            WriteChunk(output, chunk.Type, png.AsSpan(chunk.DataOffset, chunk.Length));
            if (chunk.Type == "IHDR")
            {
                WriteChunk(output, "pHYs", data);
            }
        }

        return output.ToArray();
    }

    /// <summary>Reads the pixel density, if the PNG declares one in metres.</summary>
    public static bool TryReadDpi(byte[] png, out int dpiX, out int dpiY)
    {
        dpiX = dpiY = 0;
        var phys = ReadChunks(png).FirstOrDefault(c => c.Type == "pHYs");
        if (phys.Type is null || phys.Length != 9 || png[phys.DataOffset + 8] != 1)
        {
            return false;
        }

        var x = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(phys.DataOffset, 4));
        var y = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(phys.DataOffset + 4, 4));
        dpiX = (int)Math.Round(x / InchesPerMetre);
        dpiY = (int)Math.Round(y / InchesPerMetre);
        return true;
    }

    private readonly record struct Chunk(string Type, int DataOffset, int Length);

    private static List<Chunk> ReadChunks(byte[] png)
    {
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(Signature))
        {
            throw new ArgumentException("Not a PNG file.", nameof(png));
        }

        var chunks = new List<Chunk>();
        var offset = 8;
        var sawEnd = false;
        while (offset + 12 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            var type = System.Text.Encoding.ASCII.GetString(png, offset + 4, 4);
            if (length < 0 || offset + 12 + length > png.Length)
            {
                throw new ArgumentException("The PNG is truncated or corrupt.", nameof(png));
            }

            chunks.Add(new Chunk(type, offset + 8, length));
            offset += 12 + length;
            if (type == "IEND")
            {
                sawEnd = true;
                break;
            }
        }

        if (chunks.Count == 0 || chunks[0].Type != "IHDR")
        {
            throw new ArgumentException("The PNG has no IHDR chunk.", nameof(png));
        }

        if (!sawEnd)
        {
            throw new ArgumentException("The PNG is truncated: it has no IEND chunk.", nameof(png));
        }

        return chunks;
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)data.Length);
        output.Write(number);

        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);

        var crc = 0xFFFFFFFFu;
        foreach (var b in typeBytes)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        BinaryPrimitives.WriteUInt32BigEndian(number, crc ^ 0xFFFFFFFFu);
        output.Write(number);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
