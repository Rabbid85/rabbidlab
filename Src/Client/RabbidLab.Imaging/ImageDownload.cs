using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace RabbidLab.Imaging;

/// <summary>an image from the server, checked as it comes; a dropped connection goes on from what arrived</summary>
internal sealed class ImageDownload(HttpClient http, string serverName, string server, string token, InstallOrder order)
{
    private const int BufferSize = 1024 * 1024;
    private const int MostMisses = 60;

    /// <summary>throws when the first megabyte doesn't come down</summary>
    public async Task CheckReachable()
    {
        var length = Math.Min(order.Size, BufferSize);
        using var response = await Ask(0, length - 1);
        var start = await response.Content.ReadAsByteArrayAsync();
        if (start.Length != length)
        {
            throw new InvalidOperationException("The image could not be downloaded.");
        }
    }

    public async Task Save(string path, Func<int, Task> report)
    {
        using var file = File.Create(path);
        using var hash = SHA256.Create();
        long received = 0;
        var misses = 0;
        while (received < order.Size)
        {
            try
            {
                using var response = await Ask(received, null);
                using var body = await response.Content.ReadAsStreamAsync();

                // its own buffer: a read that stalled on the connection before may still write into that one's
                var buffer = new byte[BufferSize];
                while (received < order.Size)
                {
                    var read = await Read(body, buffer, order.Size - received);
                    await file.WriteAsync(buffer, 0, read);
                    hash.TransformBlock(buffer, 0, read, null, 0);
                    received += read;
                    misses = 0;
                    await report((int) (received * 100 / order.Size));
                }
            }
            catch (Exception e) when (IsDroppedConnection(e, file))
            {
                misses++;
                if (misses > MostMisses)
                {
                    throw new InvalidOperationException($"{serverName} could not be reached for ten minutes.");
                }

                await Task.Delay(misses < 3 ? 1000 : 10000);
            }
        }

        hash.TransformFinalBlock([], 0, 0);
        if (!string.Equals(BitConverter.ToString(hash.Hash).Replace("-", ""), order.Hash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The image did not download correctly.");
        }
    }

    // a full disk is not a dropped connection
    private static bool IsDroppedConnection(Exception e, FileStream file) =>
        e is HttpRequestException or TaskCanceledException or WebException
        || (e is IOException && file.CanWrite && new DriveInfo(file.Name.Substring(0, 1)).AvailableFreeSpace > 0);

    private async Task<int> Read(Stream body, byte[] buffer, long left)
    {
        var reading = body.ReadAsync(buffer, 0, (int) Math.Min(buffer.Length, left));
        if (await Task.WhenAny(reading, Task.Delay(60000)) == reading)
        {
            var read = await reading;
            return read > 0 ? read : throw new HttpRequestException($"{serverName} closed the connection.");
        }

        // it fails once the connection is closed, when nobody waits for it any more
        _ = reading.ContinueWith(task => task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        throw new HttpRequestException($"{serverName} stopped sending.");
    }

    private async Task<HttpResponseMessage> Ask(long from, long? to)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, server + "/api/imaging/start/install/image");
        request.Headers.Add("X-Install", token);
        request.Headers.Range = new RangeHeaderValue(from, to);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == from)
        {
            return response;
        }

        var code = response.StatusCode;
        response.Dispose();
        throw code == HttpStatusCode.NotFound
            ? new InvalidOperationException("The image is not on the server any more, or this was stopped in Rabbid Lab.")
            : new HttpRequestException($"{serverName} answered {(int) code}.");
    }
}
