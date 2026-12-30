using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace RabbidLab.Setup;

/// <summary>a newer Setup on GitHub; only one with the release signature ever runs</summary>
public sealed class SetupUpdate
{
    /// <summary>the same key as the console's updater, a test compares them</summary>
    public const string ReleaseKey = "<RSAKeyValue><Modulus>1ZEOG02KEfROevDV2KTCg32ipp/XU6HOeb4J1Q5CN92cQ4kt5v3nkcC/SMnI2Su/A6eHoD4behtrvHg8h4ixfPglN7IF62AyITgA9WbSrLXdwV5VuytSNoUkwMjllx94keCsTsYcGOR94PMilYEIvxVzu7CrTOTF0au0iwjyC8oW6vixKIIi0IFmt7a+Rrn3hWWDfQdqZW1qZZP4DgaGlh659xf23SxT/qZKMdjYiBNBUmp+PkUKjtaZVwCXjTKdYu0MmUnF/D9p7TFTFOWpko5Tuw8+jsgx7KzUcLpcCwyOwWPRlj5daNmCAY39zYF8ul7XJKqnOPO0J42eolCWrp06ppgVem23bT6b7NiRGoAvJ5iZIbbPNz3bYBeB6EZsDlK5Ev1prxVSa6gpy0wSTsVEL1DQGHCnH7HjBrfRyq9rPCjk8Ag4TqmV6LfnFt1F3Z7TqlZN6aWItqVBOO8hqCXcEUpGT81AbtQsUvMJABpRyZBBMAkM0NDlFXfgYNPB</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

    /// <summary>a downloaded Setup gets this switch, it is the newest already</summary>
    public const string NoCheck = "noupdatecheck";

    private const int AnswerTimeout = 15000;

    // for one read, not for the whole download
    private const int StalledTimeout = 60000;

    public string Version = "";
    public long Size;
    public string Sha256 = "";
    public string Url = "";

    public bool IsNewer => System.Version.TryParse(Version, out var version) && version > System.Version.Parse(Engine.Version);

    /// <summary>GitHub or the disk, so Setup goes on with its own version</summary>
    public static bool IsDownloadProblem(Exception e) => e is IOException
        || e is WebException
        || e is InvalidOperationException
        || e is InvalidDataException
        || e is UnauthorizedAccessException
        || e is Win32Exception;

    /// <summary>the edition is signed too, so a Dev build never passes for a release</summary>
    public static bool ReleaseSigned(string version, string sha256, long size, string signature)
    {
        if (string.IsNullOrEmpty(signature))
        {
            return false;
        }

        var bytes = size.ToString(CultureInfo.InvariantCulture);
        var message = Encoding.UTF8.GetBytes($"{Edition.Name} release\n{version}\n{sha256.ToLowerInvariant()}\n{bytes}");
        try
        {
            using var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false };
            rsa.FromXmlString(ReleaseKey);
            return rsa.VerifyData(message, Convert.FromBase64String(signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (Exception e) when (e is FormatException || e is CryptographicException)
        {
            return false;
        }
    }

    /// <summary>the newest version, or null when GitHub doesn't answer or the signature is wrong</summary>
    public static SetupUpdate Latest()
    {
        try
        {
            using var response = Get(Edition.Updates, AnswerTimeout);
            using var stream = response.GetResponseStream();
            return FromManifest(ReadJson(stream));
        }
        catch (WebException e)
        {
            e.Response?.Dispose();
            return null;
        }
        catch (Exception e) when (e is IOException || e is XmlException || e is FormatException || e is InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>the path it was saved to; throws when it doesn't arrive whole</summary>
    public string Download()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"RabbidLab-Setup-{Version}-{Guid.NewGuid().ToString("N").Substring(0, 8)}");
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, $"RabbidLab-Setup-{Version}.exe");
            DownloadTo(path);
            return path;
        }
        catch (WebException e) when (e.Response is HttpWebResponse refused)
        {
            DeleteFolder(folder);
            var status = (int) refused.StatusCode;
            refused.Dispose();
            throw new InvalidOperationException($"GitHub returned HTTP status {status}");
        }
        catch (Exception)
        {
            DeleteFolder(folder);
            throw;
        }
    }

    /// <summary>true for a folder that Download made</summary>
    public static bool IsDownloadFolder(string path) =>
        Regex.IsMatch(Path.GetFileName(path), @"^RabbidLab-Setup-\d+\.\d+\.\d+-[0-9a-f]{8}$");

    /// <summary>starts it with this Setup's own command line and answer file</summary>
    public static Process Run(string setup, IEnumerable<string> args, Choices choices, params string[] extra)
    {
        var folder = Path.GetDirectoryName(setup);
        if (choices.ConfigFile != null && !choices.ConfigNamed)
        {
            File.Copy(choices.ConfigFile, Path.Combine(folder, "RabbidLab.xml"), true);
        }

        var line = args
            .Where(arg => CommandLine.Split(arg).Name != NoCheck)
            .Concat(extra)
            .Concat(new[] { "/" + NoCheck })
            .Select(CommandLine.Quote);
        return Process.Start(new ProcessStartInfo(setup, string.Join(" ", line))
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.CurrentDirectory,
        });
    }

    private static SetupUpdate FromManifest(XElement manifest)
    {
        var windows = manifest.Element("windows");
        if (windows == null || (string) windows.Attribute("type") != "object")
        {
            return null;
        }

        var offer = new SetupUpdate
        {
            Version = (string) windows.Element("version") ?? (string) manifest.Element("version") ?? "",
            Size = (long?) windows.Element("size") ?? 0,
            Sha256 = ((string) windows.Element("sha256") ?? "").ToLowerInvariant(),
            Url = (string) windows.Element("url") ?? "",
        };
        var isUsable = ReleaseSigned(offer.Version, offer.Sha256, offer.Size, (string) windows.Element("signature"))
            && offer.Sha256.Length == 64
            && offer.Size > 0
            && offer.Url.StartsWith(Edition.Downloads, StringComparison.OrdinalIgnoreCase);
        return isUsable ? offer : null;
    }

    private void DownloadTo(string path)
    {
        using var response = Get(Url, StalledTimeout);
        using var stream = response.GetResponseStream();
        using var file = File.Create(path);
        using var sha = SHA256.Create();

        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            file.Write(buffer, 0, read);
            sha.TransformBlock(buffer, 0, read, null, 0);
            total += read;
        }

        sha.TransformFinalBlock(buffer, 0, 0);
        var hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
        if (total != Size || hash != Sha256)
        {
            throw new InvalidDataException("the downloaded file does not match the published release (size or SHA-256 hash mismatch)");
        }
    }

    private static HttpWebResponse Get(string url, int readTimeout)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request = (HttpWebRequest) WebRequest.Create(url);
        request.UserAgent = "RabbidLab-Setup/" + Engine.Version;
        request.Timeout = AnswerTimeout;
        request.ReadWriteTimeout = readTimeout;
        return (HttpWebResponse) request.GetResponse();
    }

    // .NET Framework reads JSON as XML, a field is a child element
    private static XElement ReadJson(Stream stream)
    {
        using var text = new MemoryStream();
        stream.CopyTo(text);
        using var reader = JsonReaderWriterFactory.CreateJsonReader(text.ToArray(), XmlDictionaryReaderQuotas.Max);
        return XElement.Load(reader);
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // only a temporary folder
        }
    }
}
