using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace RabbidLab.Tests;

public sealed class FakeCompany : HttpMessageHandler
{
    private RSA key = RSA.Create(2048);
    private string kid = "k1";

    public JsonObject? Next { get; set; }

    public List<string> Forms { get; } = [];

    public void Rotate()
    {
        key = RSA.Create(2048);
        kid = "k" + Guid.NewGuid().ToString("N")[..6];
    }

    public JsonObject Keys()
    {
        var parameters = key.ExportParameters(false);
        return new JsonObject
        {
            ["keys"] = new JsonArray(new JsonObject
            {
                ["kty"] = "RSA",
                ["kid"] = kid,
                ["use"] = "sig",
                ["n"] = B64(parameters.Modulus!),
                ["e"] = B64(parameters.Exponent!),
            }),
        };
    }

    public string Mint(JsonObject body, RSA? with = null)
    {
        var head = B64(Encoding.UTF8.GetBytes(new JsonObject { ["alg"] = "RS256", ["kid"] = kid, ["typ"] = "JWT" }.ToJsonString()));
        var payload = B64(Encoding.UTF8.GetBytes(body.ToJsonString()));
        var signature = (with ?? key).SignData(
            Encoding.ASCII.GetBytes(head + "." + payload),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        return $"{head}.{payload}.{B64(signature)}";
    }

    public static string B64(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var url = request.RequestUri!.ToString();
        if (url.EndsWith("/discovery/v2.0/keys", StringComparison.Ordinal) || url == "https://www.googleapis.com/oauth2/v3/certs")
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Keys().ToJsonString(), Encoding.UTF8, "application/json"),
            };
        }

        if (url.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal) || url == "https://oauth2.googleapis.com/token")
        {
            var form = await request.Content!.ReadAsStringAsync(stop);
            lock (Forms)
            {
                Forms.Add(form);
            }

            var token = Next is null ? null : Mint(Next);
            return new HttpResponseMessage(token is null ? HttpStatusCode.BadRequest : HttpStatusCode.OK)
            {
                Content = new StringContent(
                    token is null
                        ? "{\"error\":\"invalid_grant\"}"
                        : new JsonObject { ["id_token"] = token, ["token_type"] = "Bearer" }.ToJsonString(),
                    Encoding.UTF8,
                    "application/json"),
            };
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
