using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RabbidLab.Shared;

/// <summary>something the server asks a client to do, as JSON. Which of the other values it uses depends on the action</summary>
[DataContract]
public sealed class AccountOrder
{
    public const string List = "list";
    public const string Create = "create";
    public const string Password = "password";
    public const string Enable = "enable";
    public const string Disable = "disable";
    public const string Groups = "groups";
    public const string Delete = "delete";

    /// <summary>who's in Administrators. Add has names, Remove has SIDs</summary>
    public const string Admins = "admins";

    /// <summary>a service's state for a sensor. Name can be either of its names</summary>
    public const string Service = "service";

    /// <summary>a drive's free space for a sensor</summary>
    public const string Disk = "disk";

    /// <summary>jobs are waiting, the client comes to get them</summary>
    public const string Jobs = "jobs";

    /// <summary>runs Query in the namespace Space</summary>
    public const string Wmi = "wmi";

    /// <summary>the namespaces and classes in Space</summary>
    public const string WmiClasses = "wmi-classes";

    /// <summary>sends Wake-on-LAN packets to Macs</summary>
    public const string Wake = "wake";

    public const string Processes = "processes";

    /// <summary>Name is the process ID, Query the name it must still have</summary>
    public const string EndProcess = "process-end";

    public const string Services = "services";

    /// <summary>Query is start, stop or restart</summary>
    public const string ServiceDo = "service-do";

    /// <summary>runs Query in PowerShell, in the folder Name. As SYSTEM, or as FullName when Space is user</summary>
    public const string Shell = "shell";

    /// <summary>the newest events of the last Query hours. Space has the logs, Name the levels</summary>
    public const string Events = "events";

    /// <summary>what's in the folder Name, or the drives when it's blank</summary>
    public const string Files = "files";

    /// <summary>a piece of the file Name, from the position in Query</summary>
    public const string FileRead = "file-read";

    /// <summary>a piece of the file Name, base64 in Description. Space is last on the last one, FullName replace overwrites</summary>
    public const string FileWrite = "file-write";

    /// <summary>Space is mkdir, rename or delete, Query the new name</summary>
    public const string FileDo = "file-do";

    /// <summary>what's in the key Name, or the hives when it's blank</summary>
    public const string RegKeys = "reg-keys";

    /// <summary>sets the value Query in the key Name. Space is its type, Description its data</summary>
    public const string RegSet = "reg-set";

    /// <summary>Space is newkey, renamekey, deletekey, renamevalue or deletevalue, FullName the new name</summary>
    public const string RegDo = "reg-do";

    public const string RegExport = "reg-export";

    /// <summary>the .reg file is in Description</summary>
    public const string RegImport = "reg-import";

    public const string Drives = "drives";

    /// <summary>a screenshot. FullName is whose session, Space which screen</summary>
    public const string Screen = "screen";

    /// <summary>cuts the computer off from everything but the server. Name is why</summary>
    public const string NetBlock = "net-block";
    public const string NetUnblock = "net-unblock";

    /// <summary>what neither Windows nor Active Directory takes in a name</summary>
    public static readonly char[] NotInNames = "\"/\\[]:;|=,+*?<>@".ToCharArray();

    [DataMember(Name = "id")]
    public string? Id { get; set; }

    [DataMember(Name = "action")]
    public string? Action { get; set; }

    [DataMember(Name = "space")]
    public string? Space { get; set; }

    [DataMember(Name = "query")]
    public string? Query { get; set; }

    [DataMember(Name = "name")]
    public string? Name { get; set; }

    [DataMember(Name = "fullName")]
    public string? FullName { get; set; }

    [DataMember(Name = "description")]
    public string? Description { get; set; }

    [DataMember(Name = "newPassword")]
    public string? NewPassword { get; set; }

    [DataMember(Name = "mustChange")]
    public bool MustChange { get; set; }

    [DataMember(Name = "neverExpires")]
    public bool NeverExpires { get; set; }

    [DataMember(Name = "add")]
    public List<string>? Add { get; set; }

    [DataMember(Name = "remove")]
    public List<string>? Remove { get; set; }

    [DataMember(Name = "macs", EmitDefaultValue = false)]
    public List<string>? Macs { get; set; }

    /// <summary>when the process to end was started, blank for any. With it, one that's gone already isn't an error</summary>
    [DataMember(Name = "started", EmitDefaultValue = false)]
    public string? Started { get; set; }

    /// <summary>why it can't be a Windows account name, null when it can</summary>
    public static string? BadName(string? text)
    {
        const int longest = 20;
        var name = text?.Trim() ?? "";
        if (name.Length == 0)
        {
            return "Account name is required.";
        }

        if (name.Length > longest)
        {
            return "Windows account names can be up to 20 characters.";
        }

        if (name.IndexOfAny(NotInNames) >= 0 || name.Trim('.', ' ').Length == 0)
        {
            return "Windows account names cannot contain \" / \\ [ ] : ; | = , + * ? < > or @.";
        }

        return null;
    }
}
