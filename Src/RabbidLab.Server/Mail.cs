using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace RabbidLab.Server;

public interface IMailSender
{
    /// <summary>the answer is why it didn't go</summary>
    Task<string?> Send(MailSettings settings, MailNote note, CancellationToken stop);
}

/// <summary>email over SMTP or microsoft graph</summary>
public sealed partial class Mail(SettingsStore secrets, ILogger<Mail> log) : IMailSender
{
    private static readonly HttpClient Graph = new() { Timeout = TimeSpan.FromSeconds(30) };

    public async Task<string?> Send(MailSettings settings, MailNote note, CancellationToken stop)
    {
        if (!Ready(settings))
        {
            return "The email settings are incomplete. Edit the notification and complete them.";
        }

        try
        {
            if (settings.Provider == "m365")
            {
                return await SendGraph(settings, note, stop);
            }
            await SendSmtp(settings, note, stop);
            return null;
        }
        catch (Exception e) when (IsMailProblem(e) || e is OperationCanceledException && !stop.IsCancellationRequested)
        {
            log.LogWarning(e, "Email could not be sent");
            return Why(settings, e);
        }
    }

    private static bool IsMailProblem(Exception e) =>
        e is ServiceNotConnectedException or ProtocolException or CommandException or AuthenticationException
            or SocketException or HttpRequestException or IOException
            or FormatException or InvalidOperationException or ParseException or JsonException;

    private async Task SendSmtp(MailSettings settings, MailNote note, CancellationToken stop)
    {
        using var message = MessageOf(settings, note);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(30));

        using var client = new SmtpClient { Timeout = 20000 };
        var security = settings.Security switch
        {
            "ssl" => SecureSocketOptions.SslOnConnect,
            "none" => SecureSocketOptions.None,
            _ => SecureSocketOptions.StartTls,
        };
        await client.ConnectAsync(settings.Host!, settings.Port, security, limit.Token);
        if (settings.Username is { Length: > 0 } user)
        {
            await client.AuthenticateAsync(user, secrets.TryDecrypt(settings.Password) ?? "", limit.Token);
        }
        await client.SendAsync(new SendRequest(message), limit.Token);
        await client.DisconnectAsync(true, limit.Token);
    }

    private static MimeMessage MessageOf(MailSettings settings, MailNote note)
    {
        var body = new BodyBuilder
        {
            TextBody = MailBody.Text(note),
            HtmlBody = note.Html ?? MailBody.Html(note),
        };
        foreach (var file in note.Files ?? [])
        {
            body.Attachments.Add(file.Name, file.Bytes, ContentType.Parse(file.Type));
        }

        var message = new MimeMessage { Subject = note.Subject, Body = body.ToMessageBody() };
        message.From.Add(new MailboxAddress(Product.Lab, settings.From!));
        message.To.AddRange(settings.To.Select(address => MailboxAddress.Parse(address)));
        return message;
    }

    // the app registration sends as the From mailbox, needs Mail.Send and admin consent
    private async Task<string?> SendGraph(MailSettings settings, MailNote note, CancellationToken stop)
    {
        var (token, problem) = await GraphToken(settings, stop);
        if (token is null)
        {
            return $"Microsoft 365 sign-in failed for the app registration: {problem}";
        }

        var url = $"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(settings.From!)}/sendMail";
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(GraphMail(settings, note)) };
        request.Headers.Authorization = new("Bearer", token);
        using var answer = await Graph.SendAsync(request, stop);
        if (answer.IsSuccessStatusCode)
        {
            return null;
        }
        if (answer.StatusCode == HttpStatusCode.Forbidden)
        {
            return "Access denied by Microsoft 365. The app registration requires the Mail.Send application permission with admin consent.";
        }

        var error = await answer.Content.ReadFromJsonAsync<JsonElement>(stop);
        var message = Property(error, "error") is { } inner ? Property(inner, "message")?.GetString() : null;
        return $"Microsoft 365 rejected the message: {message ?? answer.StatusCode.ToString()}";
    }

    private async Task<(string? Token, string? Problem)> GraphToken(MailSettings settings, CancellationToken stop)
    {
        var url = $"https://login.microsoftonline.com/{Uri.EscapeDataString(settings.Tenant!)}/oauth2/v2.0/token";
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = settings.ClientId!,
            ["client_secret"] = secrets.TryDecrypt(settings.ClientSecret) ?? "",
            ["scope"] = "https://graph.microsoft.com/.default",
            ["grant_type"] = "client_credentials",
        });
        using var answer = await Graph.PostAsync(url, form, stop);
        var json = await answer.Content.ReadFromJsonAsync<JsonElement>(stop);
        if (answer.IsSuccessStatusCode && Property(json, "access_token") is { } token)
        {
            return (token.GetString(), null);
        }

        // the first line says it, the rest is trace ids
        var error = Property(json, "error_description")?.GetString()?.Split('\n')[0].Trim();
        return (null, error ?? answer.StatusCode.ToString());
    }

    private static object GraphMail(MailSettings settings, MailNote note) => new
    {
        message = new
        {
            subject = note.Subject,
            body = new { contentType = "HTML", content = note.Html ?? MailBody.Html(note) },
            toRecipients = settings.To.Select(address => new { emailAddress = new { address } }),
            attachments = (note.Files ?? []).Select(file => new Dictionary<string, string>
            {
                ["@odata.type"] = "#microsoft.graph.fileAttachment",
                ["name"] = file.Name,
                ["contentType"] = file.Type,
                ["contentBytes"] = Convert.ToBase64String(file.Bytes),
            }),
        },
        saveToSentItems = false,
    };

    private static JsonElement? Property(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) ? value : null;

    private static string Why(MailSettings settings, Exception e)
    {
        var server = settings.Provider switch
        {
            "m365" => "Microsoft 365",
            "gmail" => "Gmail",
            _ => settings.Host,
        };
        var error = (e.InnerException?.Message ?? e.Message).Trim();
        var hint = settings.Provider == "gmail" ? " Gmail requires an app password, not your account password." : "";

        return e switch
        {
            OperationCanceledException => $"{server} did not respond in time.",
            AuthenticationException => $"{server} rejected the username and password.{hint} Error: {error}",
            SslHandshakeException =>
                $"Could not negotiate encryption with {server}. Check the port: 587 uses STARTTLS and 465 uses SSL/TLS. Error: {error}",
            _ => $"Could not connect to {server}, or the server rejected the message: {error}",
        };
    }
}
