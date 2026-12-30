using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace RabbidLab.Imaging;

/// <summary>sends an image in pieces, each where the server says it goes; a dropped connection goes on from what arrived</summary>
internal sealed class ImageUpload(HttpClient http, string serverName, string server, string token)
{
    private const int MostMisses = 60;

    public async Task Send(string path, CaptureOrder order, Func<int, Task> report)
    {
        using var file = File.OpenRead(path);
        var buffer = new byte[Math.Max(1 << 16, Math.Min(order.Piece, 1 << 26))];
        var sent = order.At;
        var misses = 0;
        while (sent < file.Length)
        {
            await report((int) (sent * 100 / file.Length));
            file.Position = sent;
            var length = file.Read(buffer, 0, buffer.Length);
            var before = sent;
            try
            {
                sent = await SendPiece(sent, new ByteArrayContent(buffer, 0, length));
            }
            catch (Exception e) when (e is IOException || ServerApi.IsNoAnswer(e))
            {
                // the same piece again
            }

            if (sent > before)
            {
                misses = 0;
                continue;
            }

            misses++;
            if (misses > MostMisses)
            {
                throw new InvalidOperationException($"{serverName} could not be reached for ten minutes.");
            }

            await Task.Delay(misses < 3 ? 1000 : 10000);
        }
    }

    // how much the server has now, whether or not it took this piece
    private async Task<long> SendPiece(long at, HttpContent piece)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{server}/api/imaging/start/capture/piece?at={at}")
        {
            Content = piece,
        };
        request.Headers.Add("X-Capture", token);
        using var response = await http.SendAsync(request);
        switch (response.StatusCode)
        {
            case HttpStatusCode.OK or HttpStatusCode.Conflict:
                return (await ServerApi.Read<CaptureOrder>(response)).At;
            case HttpStatusCode.NotFound:
                throw new InvalidOperationException("The capture was removed in Rabbid Lab.");
            case (HttpStatusCode) 507:
                throw new InvalidOperationException($"{serverName} could not save the image. Its drive may be full.");
            default:
                throw new HttpRequestException($"{serverName} answered {(int) response.StatusCode}.");
        }
    }
}
