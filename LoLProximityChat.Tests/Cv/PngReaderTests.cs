using System.IO.Compression;
using Xunit;

namespace LoLProximityChat.Tests.Cv;

public class PngReaderTests
{
    // 2x2 RGB image, rows filtered Sub then Up, so both the a- and b-neighbour paths are exercised
    [Fact]
    public void Decodes_filtered_rows_into_rgba()
    {
        var raw = new byte[]
        {
            1, 10, 20, 30, 5, 5, 5,      // Sub: second pixel = (15, 25, 35)
            2, 1, 1, 1, 2, 2, 2,         // Up:  (11, 21, 31), (17, 27, 37)
        };
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw);

        var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk(png, "IHDR", [0, 0, 0, 2, 0, 0, 0, 2, 8, 2, 0, 0, 0]);
        Chunk(png, "IDAT", z.ToArray());
        Chunk(png, "IEND", []);

        var (rgba, w, h) = PngReader.Decode(png.ToArray());

        Assert.Equal((2, 2), (w, h));
        Assert.Equal(new byte[] { 10, 20, 30, 255, 15, 25, 35, 255, 11, 21, 31, 255, 17, 27, 37, 255 }, rgba);
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        s.Write([(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length]);
        s.Write(System.Text.Encoding.ASCII.GetBytes(type));
        s.Write(data);
        s.Write([0, 0, 0, 0]); // CRC, not checked
    }
}
