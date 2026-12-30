using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>pictures of what's on the screens</summary>
internal static class ScreenCapture
{
    /// <summary>left to right, that's how people count them</summary>
    public static Screen[] Screens() => Screen.AllScreens.OrderBy(screen => screen.Bounds.X).ThenBy(screen => screen.Bounds.Y).ToArray();

    /// <summary>throws when Windows won't show it, like on a locked computer</summary>
    public static Bitmap Take(Screen screen)
    {
        var area = screen.Bounds;
        var picture = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);
        try
        {
            using var graphics = Graphics.FromImage(picture);
            graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
    }

    public static byte[] ToJpeg(Bitmap picture, long quality)
    {
        var jpeg = ImageCodecInfo.GetImageEncoders().First(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
        using var file = new MemoryStream();
        using var settings = new EncoderParameters(1);
        settings.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        picture.Save(file, jpeg, settings);
        return file.ToArray();
    }
}
