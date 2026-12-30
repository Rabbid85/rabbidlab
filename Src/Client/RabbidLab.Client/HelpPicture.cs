using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>a place for one picture in Ask IT for help, a screen's or a file picked instead of it</summary>
internal sealed class HelpPicture : IDisposable
{
    private const int MostScreens = 6;

    private readonly string place;

    private HelpPicture(Screen screen, string place)
    {
        Screen = screen;
        this.place = place;
        Name = place;
    }

    public Screen Screen { get; }

    /// <summary>shown under it and sent with it</summary>
    public string Name { get; private set; }

    public byte[] Jpeg { get; private set; } = Array.Empty<byte>();
    public Bitmap? Thumbnail { get; private set; }
    public DateTime CameIn { get; private set; }

    /// <summary>a plus shows in its place</summary>
    public bool IsLeftOut { get; private set; }

    public bool IsWaiting => Thumbnail is null && !IsLeftOut;

    /// <summary>"the left screen" or "Screen 4", for in a sentence</summary>
    public string PlaceInSentence => place.StartsWith("Screen ", StringComparison.Ordinal) ? place : $"the {place.ToLowerInvariant()}";

    public static List<HelpPicture> OfScreens()
    {
        var screens = ScreenCapture.Screens().Take(MostScreens).ToList();
        return screens.Select((screen, index) => new HelpPicture(screen, PlaceOf(index, screens.Count))).ToList();
    }

    public void LeaveOut()
    {
        Clear();
        Name = place;
        IsLeftOut = true;
    }

    /// <summary>waits for a new picture, name is the file's when one was picked</summary>
    public void Renew(string? name = null)
    {
        Clear();
        Name = name ?? place;
        IsLeftOut = false;
    }

    public void Fill(PictureFile picture)
    {
        Clear();
        Jpeg = picture.Jpeg;
        Thumbnail = picture.Thumbnail;
        CameIn = DateTime.UtcNow;
        IsLeftOut = false;
    }

    public void Dispose() => Clear();

    private void Clear()
    {
        Jpeg = Array.Empty<byte>();
        Thumbnail?.Dispose();
        Thumbnail = null;
    }

    private static string PlaceOf(int index, int screens) => screens switch
    {
        1 => "Your screen",
        2 => index == 0 ? "Left screen" : "Right screen",
        3 => new[] { "Left screen", "Middle screen", "Right screen" }[index],
        _ => $"Screen {index + 1}",
    };
}

/// <summary>a picture ready to send, and a small one to show</summary>
internal sealed class PictureFile
{
    private const float WidestSent = 2560;
    private const int ThumbnailWidth = 480;

    private PictureFile(byte[] jpeg, Bitmap thumbnail)
    {
        Jpeg = jpeg;
        Thumbnail = thumbnail;
    }

    public byte[] Jpeg { get; }
    public Bitmap Thumbnail { get; }

    /// <summary>null when the screen can't be read, like when it's locked</summary>
    public static PictureFile? Of(Screen screen)
    {
        try
        {
            using var picture = ScreenCapture.Take(screen);
            return From(picture);
        }
        catch (Exception e) when (e is Win32Exception or ExternalException or ArgumentException or OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>null when Windows can't open it as a picture</summary>
    public static PictureFile? Open(string path)
    {
        try
        {
            using var file = new MemoryStream(File.ReadAllBytes(path));
            using var image = Image.FromStream(file);
            using var picture = new Bitmap(image);
            return From(picture);
        }
        catch (Exception e) when (e
            is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or OutOfMemoryException
            or ExternalException)
        {
            return null;
        }
    }

    private static PictureFile From(Bitmap picture)
    {
        var scale = Math.Min(1f, WidestSent / picture.Width);
        using var sent = scale < 1f
            ? new Bitmap(picture, (int) (picture.Width * scale), (int) (picture.Height * scale))
            : (Bitmap) picture.Clone();
        var jpeg = ScreenCapture.ToJpeg(sent, 82);

        var thumbnail = new Bitmap(ThumbnailWidth, Math.Max(1, ThumbnailWidth * picture.Height / picture.Width));
        using var graphics = Graphics.FromImage(thumbnail);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.DrawImage(sent, 0, 0, thumbnail.Width, thumbnail.Height);
        return new PictureFile(jpeg, thumbnail);
    }
}
