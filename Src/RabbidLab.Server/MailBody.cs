using System.Net;

namespace RabbidLab.Server;

/// <summary>an alert as an email, plain and html</summary>
public static class MailBody
{
    public static string Text(MailNote note)
    {
        var facts = string.Join("\r\n", note.Facts.Select(fact => $"{fact.Label}: {fact.Value}"));
        return $"{note.Subject}\r\n\r\n{facts}\r\n\r\nSent by {Product.Lab}.";
    }

    public static string Html(MailNote note)
    {
        var (back, ink) = note.Tone switch
        {
            "down" => ("#FFE9EC", "#9B1C2E"),
            "up" => ("#E3F7EE", "#12683F"),
            "warn" => ("#FFF3D9", "#7A5200"),
            _ => ("#ECEEF6", "#1B1D29"),
        };

        // outlook only reads styles that are on the element itself
        return "<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#1B1D29;max-width:560px\">"
            + $"<div style=\"padding:14px 16px;border-radius:10px;background:{back};color:{ink};font-weight:700;font-size:16px\">{Encode(note.Subject)}</div>"
            + $"<table style=\"margin:16px 0;border-collapse:collapse;font-size:14px\">{string.Concat(note.Facts.Select(Row))}</table>"
            + $"<div style=\"color:#8A8FA8;font-size:12px\">Sent by {Encode(Product.Lab)}.</div></div>";
    }

    private static string Row((string Label, string Value) fact) =>
        "<tr>"
        + $"<td style=\"padding:4px 18px 4px 0;color:#6B7088;vertical-align:top\">{Encode(fact.Label)}</td>"
        + $"<td style=\"padding:4px 0\">{Encode(fact.Value)}</td>"
        + "</tr>";

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
