using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace RabbidLab.Server;

/// <summary>hands out the pages with a version on every script and style, so a browser keeps those until they change</summary>
public static partial class PageFiles
{
    private const string AskEachTime = "no-cache";
    private const string KeepForAYear = "public, max-age=31536000, immutable";

    private static readonly ConcurrentDictionary<string, string> Versions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Page> Pages = new(StringComparer.OrdinalIgnoreCase);

    private sealed record Page(byte[] Html, EntityTagHeaderValue Tag);

    [GeneratedRegex("""(?<=\s(?:src|href)=")Assets/[^"?#]+(?=")""")]
    private static partial Regex AssetLink();

    public static void UsePageFiles(this WebApplication app)
    {
        var web = app.Environment.WebRootFileProvider;

        // never /api: zipping a secret next to what someone typed gives it away
        app.UseWhen(context => !context.Request.Path.StartsWithSegments("/api"), files => files.UseResponseCompression());

        app.Use((context, next) =>
        {
            var path = context.Request.Path == "/" ? "/index.html" : context.Request.Path.Value!;
            if (!IsPage(web, path))
            {
                return next(context);
            }

            context.Response.Headers.CacheControl = AskEachTime;
            var page = Pages.GetOrAdd(path, _ => ReadPage(web, path));
            return Results.Bytes(page.Html, "text/html; charset=utf-8", entityTag: page.Tag).ExecuteAsync(context);
        });

        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = file => SetCaching(file.Context, VersionOf(web, file.Context.Request.Path.Value!)),
        });
    }

    /// <summary>a year when they asked for this very version, an old page must not keep a new file under its old address</summary>
    public static void SetCaching(HttpContext context, string version)
    {
        var isThisOne = context.Request.Query["v"] == version;
        context.Response.Headers.CacheControl = isThisOne ? KeepForAYear : AskEachTime;
    }

    private static bool IsPage(IFileProvider web, string path) =>
        path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && web.GetFileInfo(path).Exists;

    private static Page ReadPage(IFileProvider web, string path)
    {
        using var reader = new StreamReader(web.GetFileInfo(path).CreateReadStream());
        var html = AssetLink().Replace(reader.ReadToEnd(), link => $"{link.Value}?v={VersionOf(web, "/" + link.Value)}");
        var bytes = Encoding.UTF8.GetBytes(html);
        return new Page(bytes, new EntityTagHeaderValue($"\"{Hash(SHA256.HashData(bytes))}\""));
    }

    private static string VersionOf(IFileProvider web, string path) => Versions.GetOrAdd(path, _ =>
    {
        // made by Themes.cs, there is no such file
        if (path.Equals(Themes.Path, StringComparison.OrdinalIgnoreCase))
        {
            return Themes.Sheet(web).Version;
        }

        // Dev wears its own
        var file = web.GetFileInfo(Product.Dev && path == "/Assets/edition.css" ? "/Assets/edition-dev.css" : path);
        if (!file.Exists)
        {
            return "";
        }

        using var stream = file.CreateReadStream();
        return Hash(SHA256.HashData(stream));
    });

    internal static string Hash(byte[] bytes) => Convert.ToHexString(bytes)[..16];
}
