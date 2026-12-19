using System.IO.Compression;

namespace LoLProximityChat.Tests.Cv;

// Decodes the capture recorder's PNGs into the RGBA buffer MinimapDetector takes (System.Drawing doesn't run on Linux).
// shortcut: 8-bit RGB/RGBA, non-interlaced only (what Bitmap.Save writes), no CRC check; extend if a PNG says otherwise.
public static class PngReader
{
    public static (byte[] rgba, int w, int h) Read(string path) => Decode(File.ReadAllBytes(path));

    public static (byte[] rgba, int w, int h) Decode(byte[] png)
    {
        int w = 0, h = 0, channels = 0;
        var idat = new MemoryStream();
        for (int p = 8; p < png.Length;)
        {
            int len = BE(png, p);
            var type = System.Text.Encoding.ASCII.GetString(png, p + 4, 4);
            if (type == "IHDR")
            {
                (w, h) = (BE(png, p + 8), BE(png, p + 12));
                byte depth = png[p + 16], color = png[p + 17], interlace = png[p + 20];
                if (depth != 8 || interlace != 0 || (color != 2 && color != 6))
                    throw new NotSupportedException($"PNG depth {depth}, color {color}, interlace {interlace}");
                channels = color == 6 ? 4 : 3;
            }
            else if (type == "IDAT") idat.Write(png, p + 8, len);
            else if (type == "IEND") break;
            p += 12 + len;
        }

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        int stride = w * channels;
        var prev = new byte[stride];
        var row = new byte[stride];
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int filter = z.ReadByte();
            z.ReadExactly(row);
            for (int i = 0; i < stride; i++)
            {
                int a = i >= channels ? row[i - channels] : 0, b = prev[i], c = i >= channels ? prev[i - channels] : 0;
                row[i] = (byte)(row[i] + filter switch
                {
                    0 => 0, 1 => a, 2 => b, 3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new NotSupportedException($"PNG filter {filter}"),
                });
            }
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4, s = x * channels;
                (rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]) = (row[s], row[s + 1], row[s + 2], channels == 4 ? row[s + 3] : (byte)255);
            }
            (prev, row) = (row, prev);
        }
        return (rgba, w, h);
    }

    private static int BE(byte[] b, int i) => b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3];

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
