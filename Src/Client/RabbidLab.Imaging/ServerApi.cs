using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using RabbidLab.Client;

namespace RabbidLab.Imaging;

/// <summary>requests to the server on the boot media, and to nothing else</summary>
internal static class ServerApi
{
    public static HttpClient MakeClient(Media media, TimeSpan timeout, Action<bool>? onCertificate = null)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

        // only the key decides: a new computer's clock is often wrong, and Windows PE trusts no company certificate
        var handler = new WebRequestHandler
        {
            ServerCertificateValidationCallback = (_, certificate, _, _) =>
            {
                var isTrusted = certificate is not null && Pin.Matches(certificate.GetRawCertData(), media.Key);
                onCertificate?.Invoke(isTrusted);
                return isTrusted;
            },
        };
        var http = new HttpClient(handler)
        {
            Timeout = timeout,
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RabbidLab-Imaging/1.0");
        return http;
    }

    public static async Task<HttpStatusCode> Send(HttpClient http, string url, object form)
    {
        using var response = await Post(http, url, form);
        return response.StatusCode;
    }

    /// <summary>no answer when the server refuses</summary>
    public static async Task<(HttpStatusCode Code, T? Answer)> Ask<T>(HttpClient http, string url, object form)
        where T : class
    {
        using var response = await Post(http, url, form);
        return (response.StatusCode, response.IsSuccessStatusCode ? await Read<T>(response) : null);
    }

    /// <summary>tries every address; none when nothing answered, no answer when the server no longer knows the token</summary>
    public static async Task<(string? Server, T? Answer)> Find<T>(HttpClient http, Media media, string path, object form)
        where T : class
    {
        foreach (var address in media.Servers)
        {
            try
            {
                var (code, answer) = await Ask<T>(http, address + path, form);
                if (answer is not null || code == HttpStatusCode.NotFound)
                {
                    return (address, answer);
                }
            }
            catch (Exception e) when (IsNoAnswer(e))
            {
                // the next address
            }
        }

        return (null, null);
    }

    public static async Task<T> Read<T>(HttpResponseMessage response)
    {
        using var body = await response.Content.ReadAsStreamAsync();
        return (T) new DataContractJsonSerializer(typeof(T)).ReadObject(body);
    }

    /// <summary>off the network, too slow, or something else answered</summary>
    public static bool IsNoAnswer(Exception e) => e is HttpRequestException or TaskCanceledException or SerializationException;

    private static async Task<HttpResponseMessage> Post(HttpClient http, string url, object form)
    {
        using var json = new MemoryStream();
        new DataContractJsonSerializer(form.GetType()).WriteObject(json, form);
        using var content = new ByteArrayContent(json.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return await http.PostAsync(url, content);
    }
}
