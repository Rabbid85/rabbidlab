using System.IO;
using System.Text;

namespace RabbidLab.Setup;

/// <summary>console.json: the port the console listens on, and its certificate</summary>
internal static class ConsoleJson
{
    public static void Write(Choices choices, SetupLog log)
    {
        var url = $"{choices.Scheme}://*:{choices.Port}";
        var redirects = choices.Redirect && choices.Port != 80;

        var json = new StringBuilder("{\r\n  \"Kestrel\": {\r\n    \"Endpoints\": {\r\n      \"Console\": {\r\n");
        json.Append("        \"Url\": ").Append(Quote(url));
        if (choices.Https)
        {
            var subject = choices.CertificateSubject.Length > 0 ? choices.CertificateSubject : Edition.CertSubject.Substring("CN=".Length);
            json.Append(",\r\n        \"Certificate\": { \"Subject\": ").Append(Quote(subject));
            json.Append(", \"Store\": \"My\", \"Location\": \"LocalMachine\", \"AllowInvalid\": true }");
        }

        json.Append("\r\n      }\r\n    }\r\n  }");
        if (redirects)
        {
            json.Append(",\r\n  \"Redirect\": { \"Port\": 80 }");
        }

        json.Append("\r\n}\r\n");
        File.WriteAllText(ProgramFolder.ConsoleJson(choices.InstallDir), json.ToString(), new UTF8Encoding(false));
        log.Write($"The console listens on {url}" + (redirects ? ", and on port 80 to redirect to it." : "."));
    }

    private static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
