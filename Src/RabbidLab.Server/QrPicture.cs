using System.Globalization;
using System.Text;
using QRCoder;

namespace RabbidLab.Server;

public static class QrPicture
{
    /// <summary>black on white in every theme, or a phone can't read it</summary>
    public static string Of(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var rows = data.ModuleMatrix;
        var size = rows.Count;
        var dark = new StringBuilder();
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (!rows[y][x])
                {
                    continue;
                }

                // one bar for the dark ones next to each other
                var from = x;
                while (x + 1 < size && rows[y][x + 1])
                {
                    x++;
                }

                var length = x - from + 1;
                dark.Append(CultureInfo.InvariantCulture, $"M{from} {y}h{length}v1h-{length}z");
            }
        }

        const string attributes = "shape-rendering=\"crispEdges\" role=\"img\" aria-label=\"QR code\"";
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size} {size}\" {attributes}>"
            + $"<path fill=\"#fff\" d=\"M0 0h{size}v{size}H0z\"/>"
            + $"<path fill=\"#000\" d=\"{dark}\"/></svg>";
    }
}
