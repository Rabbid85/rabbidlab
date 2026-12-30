using System.Net;
using System.Text.Json;

namespace RabbidLab.Tests;

/// <summary>shortcuts for asking Rabbid Lab something in a test</summary>
internal static class TestHttp
{
    public static Task<JsonElement> GetJson(this HttpClient page, string url) => page.GetFromJsonAsync<JsonElement>(url);

    /// <summary>it has to work</summary>
    public static async Task<HttpResponseMessage> Ok(this Task<HttpResponseMessage> request) => await (await request).Ok();

    public static async Task<HttpStatusCode> Status(this Task<HttpResponseMessage> request) => (await request).StatusCode;

    public static async Task<HttpResponseMessage> Ok(this HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int) response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return response;
    }

    /// <summary>what it answers, and it has to work</summary>
    public static async Task<JsonElement> Json(this Task<HttpResponseMessage> request) => await (await request).Json();

    public static async Task<JsonElement> Json(this HttpResponseMessage response)
    {
        await response.Ok();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>the id of what was saved</summary>
    public static async Task<string> Id(this Task<HttpResponseMessage> request) => (await request.Json()).Text("id");

    public static async Task<string> Id(this HttpResponseMessage response) => (await response.Json()).Text("id");

    /// <summary>why it was refused, and it has to be</summary>
    public static async Task<string> Error(this Task<HttpResponseMessage> request) => await (await request).Error();

    public static async Task<string> Error(this HttpResponseMessage response) => (await response.Refusal()).Text("error");

    /// <summary>what is wrong with what was sent</summary>
    public static async Task<string> Refused(this Task<HttpResponseMessage> request)
    {
        var response = await request;
        var error = await response.Error();
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int) response.StatusCode}: {error}");
        return error;
    }

    /// <summary>everything a refusal says</summary>
    public static async Task<JsonElement> Refusal(this Task<HttpResponseMessage> request) => await (await request).Refusal();

    public static async Task<JsonElement> Refusal(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.False(response.IsSuccessStatusCode, $"it worked: {body}");
        return JsonSerializer.Deserialize<JsonElement>(body);
    }
}
