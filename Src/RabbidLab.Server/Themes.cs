using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace RabbidLab.Server;

public sealed record ThemeSheet(byte[] Css, string Version);

/// <summary>themes.css, every theme but Dark made out of the dark style sheets. theme-fixes.css has what comes out wrong</summary>
public static partial class Themes
{
    public const string Path = "/Assets/themes.css";

    public static readonly string[] Names = ["light", "carbon", "mocha", "slate"];

    /// <summary>The order the pages load the style sheets in, so a theme's rules overrule each other as the originals do.</summary>
    public static readonly string[] Order =
    [
        "base.css", "frame.css", "top-bar.css", "sidebar.css", "settings.css", "appearance.css", "updates.css",
        "busy.css", "opening.css", "rows.css", "check-boxes.css", "devices.css", "wmi-query.css", "run-script.css", "tables.css",
        "windows.css", "menus.css", "account-menu.css", "buttons.css", "cards.css", "command-bar.css", "tips.css", "scroll-bars.css",
        "section-layout.css", "service-account-cover.css", "drop-list.css", "inputs.css", "toasts.css", "console-address.css",
        "deploy.css", "printers.css", "dock.css", "alarm.css",
        "grid.css", "grid-columns.css", "row-arrive.css", "list-bar.css", "filter.css", "picker.css", "date-box.css",
        "parts.css", "people.css", "new-role.css", "device-panel.css", "service-account.css", "ou-picker.css", "place-picker.css",
        "lists.css", "filter-window.css", "side-panel.css", "pick-list.css", "directory.css", "members.css",
        "directory-strip.css", "links.css", "sensors.css", "alerts.css", "wiki.css", "notes.css", "signin.css", "signin-form.css", "signin-where.css", "signin-look.css", "signin-notice.css",
        "edition.css", "edition-dev.css",
    ];

    // these are for the themes already
    private static readonly string[] Skipped = ["themes.css", "theme-fixes.css"];

    private static readonly Lock Gate = new();
    private static ThemeSheet? made;

    public static void MapThemesApi(this WebApplication app)
    {
        // open like the rest of Assets, the sign-in page wears the theme too
        app.MapGet(Path, (HttpContext context) =>
        {
            var sheet = Sheet(app.Environment.WebRootFileProvider);
            PageFiles.SetCaching(context, sheet.Version);
            return Results.Bytes(sheet.Css, "text/css; charset=utf-8", entityTag: new EntityTagHeaderValue($"\"{sheet.Version}\""));
        });
    }

    /// <summary>made on the first request and kept, the style sheets only change with an update</summary>
    public static ThemeSheet Sheet(IFileProvider web)
    {
        lock (Gate)
        {
            if (made is null)
            {
                var css = Encoding.UTF8.GetBytes(Build([.. DarkSheets(web).Select(Read)]));
                made = new ThemeSheet(css, PageFiles.Hash(SHA256.HashData(css)));
            }

            return made;
        }
    }

    private static IEnumerable<IFileInfo> DarkSheets(IFileProvider web) => web.GetDirectoryContents("Assets")
        .Where(file => !file.IsDirectory && file.Name.EndsWith(".css", StringComparison.OrdinalIgnoreCase) && !Skipped.Contains(file.Name))
        .OrderBy(file => PlaceOf(file.Name))
        .ThenBy(file => file.Name, StringComparer.Ordinal);

    private static int PlaceOf(string name)
    {
        var place = Array.IndexOf(Order, name);
        return place < 0 ? Order.Length : place;
    }

    private static string Read(IFileInfo file)
    {
        using var reader = new StreamReader(file.CreateReadStream());
        return reader.ReadToEnd();
    }
}
