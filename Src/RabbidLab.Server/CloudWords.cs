using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>Microsoft's own names turned into the ones people know, a new one shows as it came</summary>
public static class CloudWords
{
    public static string GroupKind(JsonElement group)
    {
        if (group.Texts("groupTypes").Contains("Unified"))
        {
            return "Microsoft 365";
        }

        if (!group.IsTrue("securityEnabled"))
        {
            return "Distribution list";
        }

        return group.IsTrue("mailEnabled") ? "Mail-enabled security" : "Security";
    }

    public static string Join(string? trust) => trust switch
    {
        "AzureAd" => "Microsoft Entra joined",
        "ServerAd" => "Hybrid joined",
        "Workplace" => "Registered",
        _ => trust ?? "",
    };

    public static string Mailbox(string? kind) => kind switch
    {
        "UserMailbox" => "User",
        "SharedMailbox" => "Shared",
        "RoomMailbox" => "Room",
        "EquipmentMailbox" => "Equipment",
        "SchedulingMailbox" => "Scheduling",
        _ => kind ?? "",
    };

    public static string Power(string? state) => state switch
    {
        "running" => "Running",
        "deallocated" => "Stopped",
        "stopped" => "Stopped, still billed",
        "starting" => "Starting",
        "stopping" or "deallocating" => "Stopping",
        null => "Unknown",
        _ => state,
    };

    public static string License(string? part) => part switch
    {
        "O365_BUSINESS_ESSENTIALS" => "Microsoft 365 Business Basic",
        "O365_BUSINESS_PREMIUM" => "Microsoft 365 Business Standard",
        "SPB" => "Microsoft 365 Business Premium",
        "SPE_E3" => "Microsoft 365 E3",
        "SPE_E5" => "Microsoft 365 E5",
        "ENTERPRISEPACK" => "Office 365 E3",
        "ENTERPRISEPREMIUM" => "Office 365 E5",
        "STANDARDPACK" => "Office 365 E1",
        "EXCHANGESTANDARD" => "Exchange Online (Plan 1)",
        "EXCHANGEENTERPRISE" => "Exchange Online (Plan 2)",
        "AAD_PREMIUM" => "Microsoft Entra ID P1",
        "AAD_PREMIUM_P2" => "Microsoft Entra ID P2",
        "EMS" => "Enterprise Mobility + Security E3",
        "INTUNE_A" => "Microsoft Intune Plan 1",
        "FLOW_FREE" => "Power Automate Free",
        "POWER_BI_STANDARD" => "Power BI (free)",
        "TEAMS_EXPLORATORY" => "Teams Exploratory",
        "DEVELOPERPACK_E5" => "Microsoft 365 E5 Developer",
        _ => part ?? "",
    };
}
