using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using RabbidLab.Client;

namespace RabbidLab.Server;

// uninstalling the client: the code, the hour it's allowed, and telling it to go
public sealed partial class Clients
{
    public static readonly TimeSpan RemovalWindow = TimeSpan.FromHours(1);

    /// <summary>longest uninstall lock of any policy, 0 is forever. Kept here because the installer reads this file</summary>
    public int UnlockAfterDays
    {
        get
        {
            lock (file.Gate)
            {
                return file.Read().UnlockAfterDays;
            }
        }
        set
        {
            lock (file.Gate)
            {
                var saved = file.Read();
                if (saved.UnlockAfterDays == value)
                {
                    return;
                }

                saved.UnlockAfterDays = value;
                Save(saved);
            }
        }
    }

    /// <summary>the code to read out to someone. One we can't decrypt any more is replaced</summary>
    public (Client Client, string Code)? Reveal(string id)
    {
        lock (file.Gate)
        {
            if (Find(id) is not { } client)
            {
                return null;
            }

            var code = client.CodeCheck is null ? null : ReadCode(client);
            if (code is null)
            {
                code = NewCode(client);
                Save(file.Read());
            }
            return (client, UninstallCode.Show(code));
        }
    }

    /// <summary>allows it for an hour or locks it again. With now, the client uninstalls itself at its next check-in</summary>
    public Client? AllowRemoval(string id, bool allow, bool now = false) => Change(id, client =>
    {
        client.RemovalUntil = allow ? Now + RemovalWindow : null;
        client.Uninstall = allow && now;
    });

    public DateTime? RemovalUntil(Client client) => client.RemovalUntil > Now ? client.RemovalUntil : null;

    /// <summary>said once, and the hour ends with it so a reinstalled client starts locked</summary>
    public bool TakeUninstall(string id)
    {
        lock (file.Gate)
        {
            if (Find(id) is not { Uninstall: true } client)
            {
                return false;
            }

            var isAllowed = RemovalUntil(client) is not null;
            client.Uninstall = false;
            client.RemovalUntil = null;
            Save(file.Read());
            return isAllowed;
        }
    }

    // true when the code was typed on the computer since last time
    private bool CheckCode(Client client, CheckInForm form)
    {
        // clients from before uninstall codes
        if (client.Code is null || client.CodeCheck is null)
        {
            NewCode(client);
        }

        client.CodeHeld = form.Code is { Length: > 0 } && client.CodeCheck!.EndsWith(":" + form.Code, StringComparison.OrdinalIgnoreCase);

        var used = SentTime.Read(form.CodeUsed);
        var isNew = used <= Now.AddMinutes(5) && (client.CodeUsed is null || used > client.CodeUsed);
        if (isNew)
        {
            client.CodeUsed = used;
        }
        return isNew;
    }

    private string NewCode(Client client)
    {
        var code = UninstallCode.New();
        client.Code = protector.Protect(code);
        client.CodeCheck = UninstallCode.Check(code);
        client.CodeHeld = false;
        return code;
    }

    private string? ReadCode(Client client)
    {
        if (client.Code is null)
        {
            return null;
        }

        try
        {
            return protector.Unprotect(client.Code);
        }
        catch (CryptographicException)
        {
            // the keys are gone, someone moved the data folder
            return null;
        }
    }
}
