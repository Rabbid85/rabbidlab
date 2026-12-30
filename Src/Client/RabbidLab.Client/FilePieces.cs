using System;
using System.Globalization;
using System.IO;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>sends and takes files a piece at a time, for the Files tool</summary>
internal static class FilePieces
{
    // as base64 it still fits in an answer
    private const int Piece = 1024 * 1024;
    private const long LargestFile = 4L * 1024 * 1024 * 1024;

    // an upload has this after its name until all of it is here
    private const string Unfinished = ".rabbidlab-upload";

    /// <summary>the piece that starts at order.Query</summary>
    public static AccountAnswer Read(AccountOrder order)
    {
        if (Files.LocalPath(order.Name) is not { } path || !IsPosition(order.Query, out var start))
        {
            return AccountAnswer.Failed(order.Id, "Select a file to download.");
        }

        // files in use too, the way Explorer copies them
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (start > file.Length)
        {
            return AccountAnswer.Failed(order.Id, $"{Path.GetFileName(path)} changed on {Machine.Name} while it was downloading.");
        }

        file.Seek(start, SeekOrigin.Begin);
        var piece = new byte[(int) Math.Min(Piece, file.Length - start)];
        var filled = 0;
        while (filled < piece.Length)
        {
            var count = file.Read(piece, filled, piece.Length - filled);
            if (count == 0)
            {
                break;
            }

            filled += count;
        }

        return new AccountAnswer
        {
            Ok = true,
            Total = file.Length,
            Detail = Convert.ToBase64String(piece, 0, filled),
        };
    }

    /// <summary>adds a piece to an upload, and puts the file in place after the last one</summary>
    public static AccountAnswer Write(AccountOrder order)
    {
        if (Files.LocalPath(order.Name) is not { } path
            || !Files.IsName(Path.GetFileName(path))
            || !IsPosition(order.Query, out var start)
            || start > LargestFile)
        {
            return AccountAnswer.Failed(order.Id, "Choose a folder and a file name to upload to.");
        }

        if (Files.IsKept(path))
        {
            return AccountAnswer.Failed(order.Id, $"{path} is kept as it is.");
        }

        var piece = Convert.FromBase64String(order.Description ?? "");
        if (piece.Length > Piece)
        {
            return AccountAnswer.Failed(order.Id, "That piece of the file is too large.");
        }

        if (start == 0 && File.Exists(path) && order.FullName != "replace")
        {
            return AccountAnswer.Failed(order.Id, $"{Path.GetFileName(path)} is already in that folder on {Machine.Name}.");
        }

        var unfinished = path + Unfinished;
        using (var file = new FileStream(unfinished, start == 0 ? FileMode.Create : FileMode.Open, FileAccess.Write, FileShare.None))
        {
            if (file.Length != start)
            {
                return AccountAnswer.Failed(order.Id, $"The upload of {Path.GetFileName(path)} was interrupted. Upload it again.");
            }

            file.Seek(start, SeekOrigin.Begin);
            file.Write(piece, 0, piece.Length);
        }

        if (order.Space != "last")
        {
            return new AccountAnswer { Ok = true, Total = start + piece.Length };
        }

        if (File.Exists(path))
        {
            FileChanges.Delete(path);
        }

        File.Move(unfinished, path);
        return new AccountAnswer
        {
            Ok = true,
            Total = new FileInfo(path).Length,
            Detail = path,
        };
    }

    private static bool IsPosition(string? text, out long position) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out position);
}
