using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>one computer in a recovery file</summary>
public sealed class RecoveryComputer
{
    public string Id { get; set; } = "";
    public string Computer { get; set; } = "";
    public string? Os { get; set; }
    public string SecretHash { get; set; } = "";
    public DateTime Joined { get; set; }
    public DateTime? Approved { get; set; }
    public string? ApprovedBy { get; set; }

    /// <summary>its uninstall code, readable. Why the file is encrypted</summary>
    public string? Code { get; set; }
    public string? CodeCheck { get; set; }
    public string? Group { get; set; }
    public string? GroupBy { get; set; }
    public DateTime? GroupAt { get; set; }
    public string? GroupWhy { get; set; }

    // files from before groups had tiers
    public int? Tier { get; set; }
    public string? TierBy { get; set; }
    public DateTime? TierAt { get; set; }
    public string? TierWhy { get; set; }
}

/// <summary>the encrypted part of the file</summary>
public sealed class RecoveryContents
{
    /// <summary>this server's private key (PKCS#8, base64), it's how the clients know it's still us</summary>
    public string Identity { get; set; } = "";
    public List<RecoveryComputer> Computers { get; set; } = [];
}

/// <summary>the file itself. Everything but Data can be read without the passphrase</summary>
public sealed class RecoveryFile
{
    public int RabbidLabRecovery { get; set; } = 1;
    public DateTime Made { get; set; }
    public string Server { get; set; } = "";
    public string Version { get; set; } = "";
    public int Computers { get; set; }
    public int Iterations { get; set; }
    public string Salt { get; set; } = "";
    public string Nonce { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Data { get; set; } = "";
}

/// <summary>when the last file was made, for the page</summary>
public sealed class RecoveryMade
{
    public DateTime? At { get; set; }
    public string? By { get; set; }
    public int Computers { get; set; }
}

public sealed record RecoveryMakeForm(string? Passphrase);

public sealed record RecoveryRestoreForm(string? File, string? Passphrase);

/// <summary>makes and restores recovery files, so a rebuilt server gets its clients back without touching every computer</summary>
public sealed class Recovery(DataFolder folder, ServerIdentity identity, Clients clients, TimeProvider clock)
{
    public const int MinPassphrase = 12;
    private const int MaxPassphrase = 256;
    private const int Iterations = 600_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly JsonFile<RecoveryMade> made = folder.Json<RecoveryMade>("recovery-made.json", JsonStyle.Indented);

    public RecoveryMade Last()
    {
        lock (made.Gate)
        {
            return made.Read();
        }
    }

    /// <summary>what's wrong with a passphrase, null when it's fine</summary>
    public static string? Weak(string? passphrase)
    {
        if (passphrase is null || passphrase.Length < MinPassphrase)
        {
            return $"Enter a passphrase of at least {MinPassphrase} characters.";
        }

        return passphrase.Length > MaxPassphrase ? $"A passphrase can be up to {MaxPassphrase} characters." : null;
    }

    /// <summary>a new file, as text to save</summary>
    public string Make(string passphrase, string by)
    {
        var contents = new RecoveryContents
        {
            Identity = Convert.ToBase64String(identity.Export()),
            Computers = clients.ForRecovery(),
        };
        var file = new RecoveryFile
        {
            Made = clock.GetUtcNow().UtcDateTime,
            Server = Environment.MachineName,
            Version = Product.Version,
            Computers = contents.Computers.Count,
            Iterations = Iterations,
        };
        Encrypt(file, contents, passphrase);

        lock (made.Gate)
        {
            made.Save(new RecoveryMade { At = file.Made, By = by, Computers = file.Computers });
        }

        return JsonSerializer.Serialize(file, JsonStyle.Indented);
    }

    /// <summary>opens a file. File comes back even without the passphrase, Contents only with the right one</summary>
    public static (RecoveryContents? Contents, RecoveryFile? File, string? Problem) Open(string? text, string? passphrase)
    {
        if (Parse(text) is not { } file)
        {
            return (null, null, $"This is not a {Product.Title} recovery file.");
        }

        if (string.IsNullOrEmpty(passphrase))
        {
            return (null, file, "Enter the file's passphrase.");
        }

        try
        {
            var contents = Decrypt(file, passphrase);
            return contents is { Identity.Length: > 0 }
                ? (contents, file, null)
                : (null, file, "The recovery file holds no identity.");
        }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException or JsonException)
        {
            // AES-GCM won't say which of the two it was
            return (null, file, "The passphrase is incorrect, or the file has been changed.");
        }
    }

    /// <summary>this server takes over the file's identity and gets the computers it doesn't have yet</summary>
    public (int Added, int Here, string? Problem) Restore(string? text, string? passphrase)
    {
        var (contents, _, problem) = Open(text, passphrase);
        if (contents is null)
        {
            return (0, 0, problem);
        }

        if (ReadIdentity(contents) is not { } key)
        {
            return (0, 0, "The recovery file's identity can't be read.");
        }

        identity.Replace(key);
        var (added, here) = clients.Restore(contents.Computers);
        return (added, here, null);
    }

    private static RecoveryFile? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            var file = JsonSerializer.Deserialize<RecoveryFile>(text, JsonStyle.Indented);

            // a made-up file could ask for billions of rounds and hang the server
            return file is { RabbidLabRecovery: 1, Data.Length: > 0, Iterations: >= 100_000 and <= 10_000_000 } ? file : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Encrypt(RecoveryFile file, RecoveryContents contents, string passphrase)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(contents, JsonStyle.Indented);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var data = new byte[plain.Length];
        var key = KeyFrom(passphrase, salt, file.Iterations);

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plain, data, tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }

        file.Salt = Convert.ToBase64String(salt);
        file.Nonce = Convert.ToBase64String(nonce);
        file.Tag = Convert.ToBase64String(tag);
        file.Data = Convert.ToBase64String(data);
    }

    private static RecoveryContents? Decrypt(RecoveryFile file, string passphrase)
    {
        var nonce = Convert.FromBase64String(file.Nonce);
        var tag = Convert.FromBase64String(file.Tag);
        var data = Convert.FromBase64String(file.Data);
        var plain = new byte[data.Length];
        var key = KeyFrom(passphrase, Convert.FromBase64String(file.Salt), file.Iterations);

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, data, tag, plain);
            return JsonSerializer.Deserialize<RecoveryContents>(plain, JsonStyle.Indented);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static byte[] KeyFrom(string passphrase, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, KeySize);

    private static byte[]? ReadIdentity(RecoveryContents contents)
    {
        try
        {
            var key = Convert.FromBase64String(contents.Identity);
            using var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(key, out _);
            return key;
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return null;
        }
    }
}

public static class RecoveryApi
{
    public static void MapRecoveryApi(this WebApplication app)
    {
        app.MapGet("/api/recovery", (HttpContext context, Recovery recovery, Clients clients) =>
        {
            if (!Access.Can(context, Permissions.SeatsRecovery))
            {
                return Access.NotAllowed();
            }

            var last = recovery.Last();
            return Results.Ok(new
            {
                at = last.At,
                by = last.By,
                computers = last.Computers,
                now = clients.All().Count(c => c.Approved is not null),
                minPassphrase = Recovery.MinPassphrase,
            });
        });

        app.MapPost("/api/recovery/make", (
            RecoveryMakeForm form,
            HttpContext context,
            Recovery recovery,
            Confirmations confirm,
            ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsRecovery) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }

            if (Recovery.Weak(form.Passphrase) is { } weak)
            {
                return Results.BadRequest(new { error = weak });
            }

            var file = recovery.Make(form.Passphrase!, ActivityLog.Who(context));
            var last = recovery.Last();
            log.Record(
                context,
                "clients",
                "recovery.make",
                "Made a recovery file",
                "ok",
                $"This server's identity and {Computers(last.Computers)}, with their uninstall codes, encrypted with a passphrase.");
            return Results.Ok(new { name = $"RabbidLab-recovery-{last.At:yyyy-MM-dd}.json", file });
        });

        app.MapPost("/api/recovery/look", (RecoveryRestoreForm form, HttpContext context) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsRecovery) is { } refused)
            {
                return refused;
            }

            var (_, file, problem) = Recovery.Open(form.File, null);
            return file is null
                ? Results.BadRequest(new { error = problem })
                : Results.Ok(new { made = file.Made, server = file.Server, version = file.Version, computers = file.Computers });
        });

        app.MapPost("/api/recovery/restore", (
            RecoveryRestoreForm form,
            HttpContext context,
            Recovery recovery,
            Confirmations confirm,
            ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsRecovery) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }

            var (added, here, problem) = recovery.Restore(form.File, form.Passphrase);
            if (problem is not null)
            {
                log.Record(context, "clients", "recovery.restore", "Could not restore a recovery file", "failed", problem);
                return Results.BadRequest(new { error = problem });
            }

            DeviceGroups.FromTiers(context.RequestServices);

            var alreadyHere = here > 0 ? $", {here} already here" : "";
            log.Record(
                context,
                "clients",
                "recovery.restore",
                "Restored a recovery file",
                "ok",
                $"This server has the identity from the file. {Computers(added)} added{alreadyHere}.");
            return Results.Ok(new { added, here });
        });
    }

    private static string Computers(int count) => count == 1 ? "1 computer" : $"{count} computers";
}
