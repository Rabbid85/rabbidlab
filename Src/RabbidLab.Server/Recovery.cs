using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>One computer in a recovery file: what its client proves itself with, and its uninstall code as it is typed.</summary>
public sealed class RecoveryComputer
{
    public string Id { get; set; } = "";
    public string Computer { get; set; } = "";
    public string? Os { get; set; }
    public string SecretHash { get; set; } = "";
    public DateTime Joined { get; set; }
    public DateTime? Approved { get; set; }
    public string? ApprovedBy { get; set; }
    public string? Code { get; set; }
    public string? CodeCheck { get; set; }
    public int? Tier { get; set; }
    public string? TierBy { get; set; }
    public DateTime? TierAt { get; set; }
    public string? TierWhy { get; set; }
}

/// <summary>What a recovery file holds once its passphrase has opened it.</summary>
public sealed class RecoveryContents
{
    /// <summary>The server's identity key (PKCS#8, base64): what its clients know it by when its certificate changes.</summary>
    public string Identity { get; set; } = "";
    public List<RecoveryComputer> Computers { get; set; } = [];
}

/// <summary>The file itself: who made it and when in the clear, the rest encrypted with a key made from the passphrase.</summary>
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

public sealed class RecoveryMade
{
    public DateTime? At { get; set; }
    public string? By { get; set; }
    public int Computers { get; set; }
}

public sealed record RecoveryMakeForm(string? Passphrase);

public sealed record RecoveryRestoreForm(string? File, string? Passphrase);

/// <summary>
/// The recovery file: this server's identity and every computer's place in it and uninstall code, in one file encrypted
/// with a passphrase. Both exist only here, encrypted to this machine, so a server that is lost and built again is a
/// stranger to every client: none checks in, and no uninstall code or network block can be lifted from it. Restored
/// into a new server at the same address, the clients take its new certificate by themselves (the identity vouches for
/// it), check in as the computers they were, and their codes work. The key is made from the passphrase with PBKDF2
/// (SHA-256, 600,000 rounds); the contents are sealed with AES-256-GCM, so a wrong passphrase or a changed file opens nothing.
/// </summary>
public sealed class Recovery(DataFolder folder, ServerIdentity identity, Clients clients, TimeProvider clock)
{
    public const int MinPassphrase = 12;
    public const int Iterations = 600_000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<RecoveryMade> made = folder.Json<RecoveryMade>("recovery-made.json", Json);

    /// <summary>When one was last made, by whom and with how many computers; for the page.</summary>
    public RecoveryMade Last()
    {
        lock (made.Gate)
        {
            return made.Read();
        }
    }

    /// <summary>Why a passphrase won't do, or null when it will.</summary>
    public static string? Weak(string? passphrase) =>
        passphrase is null || passphrase.Length < MinPassphrase ? $"Enter a passphrase of at least {MinPassphrase} characters." : passphrase.Length > 256 ? "A passphrase can be up to 256 characters." : null;

    private static byte[] KeyFrom(string passphrase, byte[] salt, int iterations) => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, 32);

    /// <summary>Makes the file, as text to save.</summary>
    public string Make(string passphrase, string by)
    {
        var contents = new RecoveryContents { Identity = Convert.ToBase64String(identity.Export()), Computers = clients.ForRecovery() };
        var plain = JsonSerializer.SerializeToUtf8Bytes(contents, Json);
        var (salt, nonce, tag, sealedData) = (RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(12), new byte[16], new byte[plain.Length]);
        var key = KeyFrom(passphrase, salt, Iterations);
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plain, sealedData, tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
        var now = clock.GetUtcNow().UtcDateTime;
        lock (made.Gate)
        {
            made.Save(new RecoveryMade { At = now, By = by, Computers = contents.Computers.Count });
        }
        return JsonSerializer.Serialize(new RecoveryFile
        {
            Made = now, Server = Environment.MachineName, Version = Product.Version, Computers = contents.Computers.Count, Iterations = Iterations,
            Salt = Convert.ToBase64String(salt), Nonce = Convert.ToBase64String(nonce), Tag = Convert.ToBase64String(tag), Data = Convert.ToBase64String(sealedData),
        }, Json);
    }

    /// <summary>Opens a file with its passphrase; the contents, or why not.</summary>
    public static (RecoveryContents? Contents, RecoveryFile? File, string? Problem) Open(string? text, string? passphrase)
    {
        RecoveryFile? file;
        try
        {
            file = string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<RecoveryFile>(text, Json);
        }
        catch (JsonException)
        {
            file = null;
        }
        if (file is not { RabbidLabRecovery: 1 } || file.Data.Length == 0 || file.Iterations is < 100_000 or > 10_000_000)
        {
            return (null, null, $"This is not a {Product.Title} recovery file.");
        }
        if (string.IsNullOrEmpty(passphrase))
        {
            return (null, file, "Enter the file's passphrase.");
        }
        byte[]? key = null;
        try
        {
            var (salt, nonce, tag, data) = (Convert.FromBase64String(file.Salt), Convert.FromBase64String(file.Nonce), Convert.FromBase64String(file.Tag), Convert.FromBase64String(file.Data));
            key = KeyFrom(passphrase, salt, file.Iterations);
            var plain = new byte[data.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, data, tag, plain);
            var contents = JsonSerializer.Deserialize<RecoveryContents>(plain, Json);
            CryptographicOperations.ZeroMemory(plain);
            return contents is { Identity.Length: > 0 } ? (contents, file, null) : (null, file, "The recovery file holds no identity.");
        }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException or JsonException)
        {
            // AES-GCM opens nothing unless the key and every byte are right: which of the two was wrong, it does not say.
            return (null, file, "The passphrase is incorrect, or the file has been changed.");
        }
        finally
        {
            if (key is not null)
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    /// <summary>
    /// Restores a file into this server: its identity takes the place of this server's, and each computer in it that this
    /// server does not have is added, with its uninstall code. Computers already here are left as they are. How many were
    /// added and how many were here already, or why not.
    /// </summary>
    public (int Added, int Here, string? Problem) Restore(string? text, string? passphrase)
    {
        var (contents, _, problem) = Open(text, passphrase);
        if (contents is null)
        {
            return (0, 0, problem);
        }
        byte[] key;
        try
        {
            key = Convert.FromBase64String(contents.Identity);
            using var check = RSA.Create();
            check.ImportPkcs8PrivateKey(key, out _);
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return (0, 0, "The recovery file's identity can't be read.");
        }
        identity.Replace(key);
        var (added, here) = clients.Restore(contents.Computers);
        return (added, here, null);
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
            var now = clients.All().Count(c => c.Approved is not null);
            return Results.Ok(new { at = last.At, by = last.By, computers = last.Computers, now, minPassphrase = Recovery.MinPassphrase });
        });

        // The file's text, for the page to save. Who is asking is confirmed first: it holds every computer's uninstall code.
        app.MapPost("/api/recovery/make", (RecoveryMakeForm form, HttpContext context, Recovery recovery, Confirmations confirm, ActivityLog log) =>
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
            log.Record(context, "clients", "recovery.make", "Made a recovery file", "ok", $"This server's identity and {last.Computers} computer{(last.Computers == 1 ? "" : "s")}, with their uninstall codes, encrypted with a passphrase.");
            return Results.Ok(new { name = $"RabbidLab-recovery-{last.At:yyyy-MM-dd}.json", file });
        });

        // What a file is, read without its passphrase: for the window to say before anything is restored.
        app.MapPost("/api/recovery/look", (RecoveryRestoreForm form, HttpContext context) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsRecovery) is { } refused)
            {
                return refused;
            }
            var (_, file, problem) = Recovery.Open(form.File, null);
            return file is null ? Results.BadRequest(new { error = problem }) : Results.Ok(new { made = file.Made, server = file.Server, version = file.Version, computers = file.Computers });
        });

        app.MapPost("/api/recovery/restore", (RecoveryRestoreForm form, HttpContext context, Recovery recovery, Confirmations confirm, ActivityLog log) =>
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
            log.Record(context, "clients", "recovery.restore", "Restored a recovery file", "ok",
                $"This server has the identity from the file. {added} computer{(added == 1 ? "" : "s")} added{(here > 0 ? $", {here} already here" : "")}.");
            return Results.Ok(new { added, here });
        });
    }
}
