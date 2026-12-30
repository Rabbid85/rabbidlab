using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>a picture of somebody's screen for IT. The service has no screen, so it starts this program as them to take it</summary>
internal static class Screenshot
{
    private const int Widest = 1920;
    private const long Quality = 80;
    private const long LargestPicture = 16 * 1024 * 1024;
    private const long LargestNote = 4096;

    private const string PictureName = "shot.jpg";
    private const string ScreensName = "screens.txt";
    private const string ErrorName = "error.txt";

    private static readonly TimeSpan LongestRun = TimeSpan.FromSeconds(20);

    public static bool Is(AccountOrder order) => order.Action == AccountOrder.Screen;

    /// <summary>FullName is whose screen, empty for whoever is signed in. Space is which one, from 0 at the left</summary>
    public static AccountAnswer Do(AccountOrder order)
    {
        if (Machine.SessionOf(order.FullName) is not { } session)
        {
            return AccountAnswer.Failed(order.Id, string.IsNullOrWhiteSpace(order.FullName)
                ? $"Nobody is signed in to {Machine.Name}, so there is no screen to take."
                : $"{order.FullName} is not signed in to {Machine.Name} now.");
        }

        using var person = AsUser.Open(session, out var problem);
        if (person is null)
        {
            return AccountAnswer.Failed(order.Id, problem ?? $"Could not take a screenshot on {Machine.Name}.");
        }

        // the folder is theirs, so everything in it happens as them and never as SYSTEM
        var folder = Path.Combine(person.Temp, "RabbidLab-" + Guid.NewGuid().ToString("N"));
        try
        {
            return TakeAs(person, folder, order);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return AccountAnswer.Failed(order.Id, $"Could not take a screenshot on {Machine.Name}: {e.Message.Trim()}");
        }
        finally
        {
            AsUser.As(person, () => TryDelete(folder));
        }
    }

    /// <summary>this is the part that runs as the person, it leaves the files in the folder</summary>
    public static int Take(string folder, string index)
    {
        try
        {
            var screens = ScreenCapture.Screens();
            var number = NumberOf(index);
            if (number >= screens.Length)
            {
                number = 0;
            }

            using var picture = ScreenCapture.Take(screens[number]);
            File.WriteAllBytes(Path.Combine(folder, PictureName), ToSend(picture));
            File.WriteAllText(
                Path.Combine(folder, ScreensName), string.Join("|", screens.Length, number, picture.Width, picture.Height));
            return 0;
        }
        catch (Exception e) when (e is ExternalException or ArgumentException or IOException)
        {
            File.WriteAllText(Path.Combine(folder, ErrorName), e.Message);
            return 1;
        }
    }

    /// <summary>the person sees that it happened</summary>
    public static int Tell()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var note = new NoteWindow();
        Application.Run(note);
        return 0;
    }

    private static AccountAnswer TakeAs(AsUser.Session person, string folder, AccountOrder order)
    {
        AsUser.As(person, () => Directory.CreateDirectory(folder));
        var program = $"\"{Application.ExecutablePath}\"";
        var ran = AsUser.Run(person, $"{program} --screenshot \"{folder}\" {NumberOf(order.Space)}", person.Profile, LongestRun);

        var picture = AsUser.As(person, () => AsUser.ReadAtMost(Path.Combine(folder, PictureName), LargestPicture));
        var error = AsUser.As(person, () => ReadNote(folder, ErrorName));
        if (ran.Error is not null || picture is null)
        {
            return AccountAnswer.Failed(order.Id, ran.Error ?? WhyNot(ran.Late, error));
        }

        var screens = AsUser.As(person, () => ReadNote(folder, ScreensName));
        if (order.Description == "note")
        {
            AsUser.Start(person, $"{program} --it-note", person.Profile);
        }

        return new AccountAnswer { Ok = true, Detail = Convert.ToBase64String(picture), State = screens };
    }

    private static string WhyNot(bool isLate, string error)
    {
        if (isLate)
        {
            return "Taking the screenshot did not finish in time.";
        }

        return error.Length > 0
            ? $"Windows on {Machine.Name} did not give the picture: {error.TrimEnd('.')}."
            : "The screen could not be taken. It may be locked.";
    }

    private static string ReadNote(string folder, string name) =>
        AsUser.ReadAtMost(Path.Combine(folder, name), LargestNote) is { } bytes ? Encoding.UTF8.GetString(bytes).Trim() : "";

    private static bool TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // it's in their temp folder, Windows clears that in time
            return false;
        }
    }

    private static int NumberOf(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static byte[] ToSend(Bitmap picture)
    {
        if (picture.Width <= Widest)
        {
            return ScreenCapture.ToJpeg(picture, Quality);
        }

        var height = (int) Math.Round((double) picture.Height * Widest / picture.Width);
        using var smaller = new Bitmap(Widest, height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(smaller))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(picture, 0, 0, Widest, height);
        }

        return ScreenCapture.ToJpeg(smaller, Quality);
    }
}
