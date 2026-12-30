using System.IO;
using System.Threading;

namespace RabbidLab.Client;

/// <summary>swaps a new version of a file in, so nobody ever finds half of one</summary>
internal static class WholeFile
{
    private const int MostTries = 4;
    private const int BetweenTries = 50;

    public static void Write(string path, byte[] content)
    {
        var temp = path + ".tmp";
        using (var file = File.Create(temp))
        {
            file.Write(content, 0, content.Length);

            // or a power cut right after this leaves it blank
            file.Flush(flushToDisk: true);
        }

        Swap(temp, path);
    }

    // somebody could be reading the old one right now
    private static void Swap(string temp, string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Replace(temp, path, null);
                }
                else
                {
                    File.Move(temp, path);
                }

                return;
            }
            catch (IOException) when (attempt < MostTries)
            {
                Thread.Sleep(BetweenTries);
            }
        }
    }
}
