using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>the read-only lists of Entra ID, Exchange, Microsoft 365 and Azure, shaped for the grid</summary>
public static class CloudLists
{
    private const string UserFields =
        "id,displayName,userPrincipalName,mail,accountEnabled,jobTitle,department,onPremisesSyncEnabled,assignedLicenses,createdDateTime,userType";
    private const string GroupFields =
        "id,displayName,mail,groupTypes,securityEnabled,mailEnabled,membershipRule,onPremisesSyncEnabled,description,createdDateTime";
    private const string DeviceFields =
        "id,displayName,operatingSystem,operatingSystemVersion,trustType,isCompliant,isManaged,approximateLastSignInDateTime,accountEnabled,registrationDateTime";
    private const int MostQuarantined = 500;

    public static void MapCloudLists(this WebApplication app)
    {
        Map(app, "entra/users", cloud => cloud.GraphList($"users?$select={UserFields}&$top=999"), ToUser);
        Map(app, "entra/groups", cloud => cloud.GraphList($"groups?$select={GroupFields}&$top=999"), ToGroup);
        Map(app, "entra/devices", cloud => cloud.GraphList($"devices?$select={DeviceFields}&$top=999"), ToDevice);
        Map(app, "entra/roles", cloud => cloud.GraphList("directoryRoles?$expand=members($select=id,displayName,userPrincipalName)"), ToRole);
        Map(app, "m365/licenses", cloud => cloud.GraphList("subscribedSkus"), ToLicense);
        Map(app, "exchange/mailboxes", cloud => cloud.Exchange("Get-Mailbox", Unlimited()), ToMailbox);
        Map(app, "exchange/groups", cloud => cloud.Exchange("Get-DistributionGroup", Unlimited()), ToMailGroup);
        Map(app, "exchange/contacts", cloud => cloud.Exchange("Get-MailContact", Unlimited()), ToContact);
        Map(app, "exchange/rules", cloud => cloud.Exchange("Get-TransportRule"), ToRule);
        Map(app, "exchange/quarantine", ReadQuarantine, ToQuarantined);
        Map(app, "azure/subscriptions", cloud => cloud.Subscriptions(), ToSubscription);
        Map(app, "azure/machines", ReadMachines);
    }

    private static void Map(
        WebApplication app,
        string list,
        Func<MicrosoftCloud, Task<List<JsonElement>>> read,
        Func<JsonElement, object> shape) =>
        Map(app, list, async cloud => [.. (await read(cloud)).Select(shape)]);

    private static void Map(WebApplication app, string list, Func<MicrosoftCloud, Task<List<object>>> read) =>
        app.MapGet($"/api/cloud/{list}", async (HttpContext context, MicrosoftCloud cloud) =>
        {
            if (!Access.Can(context, Permissions.CloudView))
            {
                return Access.NotAllowed();
            }

            try
            {
                return Results.Ok(await read(cloud));
            }
            catch (CloudProblem e)
            {
                return Results.BadRequest(new { error = e.Message });
            }
        });

    private static JsonObject Unlimited() => new() { ["ResultSize"] = "Unlimited" };

    private static Task<List<JsonElement>> ReadQuarantine(MicrosoftCloud cloud) =>
        cloud.Exchange("Get-QuarantineMessage", new JsonObject { ["PageSize"] = MostQuarantined }, MostQuarantined);

    private static object ToUser(JsonElement user) => new
    {
        id = user.Text("id"),
        name = user.Text("displayName"),
        upn = user.Text("userPrincipalName"),
        mail = user.Text("mail"),
        enabled = user.IsTrue("accountEnabled"),
        title = user.Text("jobTitle"),
        department = user.Text("department"),
        synced = user.IsTrue("onPremisesSyncEnabled"),
        licenses = user.Items("assignedLicenses").Count(),
        created = user.Text("createdDateTime"),
        guest = user.Text("userType") == "Guest",
    };

    private static object ToGroup(JsonElement group) => new
    {
        id = group.Text("id"),
        name = group.Text("displayName"),
        mail = group.Text("mail"),
        description = group.Text("description"),
        created = group.Text("createdDateTime"),
        kind = CloudWords.GroupKind(group),
        dynamic = group.Text("membershipRule") is not null,
        synced = group.IsTrue("onPremisesSyncEnabled"),
    };

    private static object ToDevice(JsonElement device) => new
    {
        id = device.Text("id"),
        name = device.Text("displayName"),
        os = $"{device.Text("operatingSystem")} {device.Text("operatingSystemVersion")}".Trim(),
        join = CloudWords.Join(device.Text("trustType")),
        compliant = device.YesNo("isCompliant"),
        managed = device.IsTrue("isManaged"),
        enabled = device.IsTrue("accountEnabled"),
        seen = device.Text("approximateLastSignInDateTime"),
        registered = device.Text("registrationDateTime"),
    };

    private static object ToRole(JsonElement role) => new
    {
        id = role.Text("id"),
        name = role.Text("displayName"),
        description = role.Text("description"),
        members = role.Items("members").Select(member => new
        {
            id = member.Text("id"),
            name = member.Text("displayName"),
            upn = member.Text("userPrincipalName"),
            kind = member.Text("@odata.type")?.Replace("#microsoft.graph.", "") ?? "",
        }),
    };

    private static object ToLicense(JsonElement license) => new
    {
        id = license.Text("skuId"),
        name = CloudWords.License(license.Text("skuPartNumber")),
        part = license.Text("skuPartNumber"),
        state = license.Text("capabilityStatus"),
        total = license.Number("prepaidUnits", "enabled") ?? 0,
        used = license.Number("consumedUnits") ?? 0,
    };

    private static object ToMailbox(JsonElement mailbox) => new
    {
        id = mailbox.Text("ExternalDirectoryObjectId") ?? mailbox.Text("Guid"),
        name = mailbox.Text("DisplayName"),
        address = mailbox.Text("PrimarySmtpAddress"),
        alias = mailbox.Text("Alias"),
        kind = CloudWords.Mailbox(mailbox.Text("RecipientTypeDetails")),
        hidden = mailbox.IsTrue("HiddenFromAddressListsEnabled"),
        forwarding = mailbox.Text("ForwardingSmtpAddress") ?? mailbox.Text("ForwardingAddress"),
        archive = mailbox.Text("ArchiveStatus"),
        litigation = mailbox.IsTrue("LitigationHoldEnabled"),
        created = mailbox.Text("WhenCreated"),
        addresses = mailbox.Texts("EmailAddresses")
            .Where(address => address.StartsWith("smtp:", StringComparison.OrdinalIgnoreCase))
            .Select(address => address[5..]),
    };

    private static object ToMailGroup(JsonElement group) => new
    {
        id = group.Text("ExternalDirectoryObjectId") ?? group.Text("Guid"),
        name = group.Text("DisplayName"),
        address = group.Text("PrimarySmtpAddress"),
        kind = group.Text("RecipientTypeDetails") == "MailUniversalSecurityGroup" ? "Mail-enabled security" : "Distribution list",
        outside = group.YesNo("RequireSenderAuthenticationEnabled") == false,
        owners = group.Texts("ManagedBy"),
    };

    private static object ToContact(JsonElement contact) => new
    {
        id = contact.Text("Guid"),
        name = contact.Text("DisplayName"),
        address = contact.Text("ExternalEmailAddress")?.Replace("SMTP:", "", StringComparison.OrdinalIgnoreCase),
        hidden = contact.IsTrue("HiddenFromAddressListsEnabled"),
    };

    private static object ToRule(JsonElement rule) => new
    {
        id = rule.Text("Guid"),
        name = rule.Text("Name"),
        state = rule.Text("State"),
        priority = rule.Number("Priority"),
        mode = rule.Text("Mode"),
        description = rule.Text("Description"),
    };

    private static object ToQuarantined(JsonElement message) => new
    {
        id = message.Text("Identity"),
        subject = message.Text("Subject"),
        sender = message.Text("SenderAddress"),
        to = message.Texts("RecipientAddress"),
        why = message.Text("QuarantineTypes") ?? message.Text("Type"),
        received = message.Text("ReceivedTime"),
        expires = message.Text("Expires"),
        released = message.IsTrue("Released"),
    };

    private static object ToSubscription(JsonElement subscription) => new
    {
        id = subscription.Text("subscriptionId"),
        name = subscription.Text("displayName"),
        state = subscription.Text("state"),
    };

    private static async Task<List<object>> ReadMachines(MicrosoftCloud cloud)
    {
        var rows = new List<object>();
        foreach (var subscription in await cloud.Subscriptions())
        {
            var path = $"subscriptions/{subscription.Text("subscriptionId")}/providers/Microsoft.Compute/virtualMachines";
            var machines = await cloud.AzureList($"{path}?api-version=2024-07-01&statusOnly=true");
            rows.AddRange(machines.Select(machine => ToMachine(machine, subscription.Text("displayName"))));
        }

        return rows;
    }

    private static object ToMachine(JsonElement machine, string? subscription)
    {
        var id = machine.Text("id") ?? "";
        return new
        {
            id,
            name = machine.Text("name"),
            subscription,
            group = GroupIn(id),
            location = machine.Text("location"),
            size = machine.Text("properties", "hardwareProfile", "vmSize"),
            os = machine.Text("properties", "storageProfile", "osDisk", "osType"),
            power = CloudWords.Power(PowerOf(machine)),
        };
    }

    // /subscriptions/../resourceGroups/the-one-we-want/providers/..
    private static string? GroupIn(string id) =>
        id.Split('/').SkipWhile(part => !part.Equals("resourceGroups", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();

    private static string? PowerOf(JsonElement machine)
    {
        const string prefix = "PowerState/";
        return machine
            .Items("properties", "instanceView", "statuses")
            .Select(status => status.Text("code"))
            .FirstOrDefault(code => code?.StartsWith(prefix, StringComparison.Ordinal) == true)?[prefix.Length..];
    }
}
