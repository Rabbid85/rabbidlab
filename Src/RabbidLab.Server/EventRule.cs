using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>one condition on an alert, like group is Domain Admins</summary>
public sealed class RuleCondition
{
    public string Field { get; set; } = "";
    public string Op { get; set; } = "is";
    public string Value { get; set; } = "";
}

/// <summary>an alert someone set up: what sets it off and where it goes</summary>
public sealed class EventRule
{
    public string Id { get; set; } = "";
    public string Event { get; set; } = "";

    /// <summary>empty shows the event's name</summary>
    public string Name { get; set; } = "";

    /// <summary>how many within Minutes, 1 for every time</summary>
    public int Times { get; set; } = 1;
    public int Minutes { get; set; } = 10;

    /// <summary>counted per account, address, computer or group, or all together</summary>
    public string Per { get; set; } = "account";

    /// <summary>counts different accounts, addresses or computers. Empty counts times</summary>
    public string Distinct { get; set; } = "";

    public List<RuleCondition> Conditions { get; set; } = [];

    /// <summary>servers, workstations, or empty for both</summary>
    public string Computers { get; set; } = "";

    /// <summary>minutes without a check-in</summary>
    public int After { get; set; } = 15;

    /// <summary>how full a disk gets</summary>
    public int Percent { get; set; } = 90;

    public string Severity { get; set; } = "warning";

    /// <summary>notification ids, on top of the ones that get every alert of this severity</summary>
    public List<string> To { get; set; } = [];

    /// <summary>only in files from before 1.1.480, read once</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Types { get; set; }

    /// <summary>true goes out in quiet hours too</summary>
    public bool Quiet { get; set; }
    public bool On { get; set; } = true;

    /// <summary>only about this user, set by Alert me</summary>
    public string? About { get; set; }
    public string? AboutName { get; set; }

    /// <summary>a people workflow for that user, once someone approves it</summary>
    public string? Workflow { get; set; }

    /// <summary>builtin, new, list or user: where it was made</summary>
    public string From { get; set; } = "new";
    public string By { get; set; } = "";
    public DateTime Made { get; set; }
}

public sealed class EventRulesFile
{
    public List<EventRule> Rules { get; set; } = [];

    // each of these runs once per server, see EventAlerts.Settle
    public bool Seeded { get; set; }
    public bool ServiceAccount { get; set; }
    public bool Channelled { get; set; }
    public bool Programs { get; set; }
}

/// <summary>an alert that went off</summary>
public sealed class FiredAlert
{
    public string Id { get; set; } = "";
    public string Rule { get; set; } = "";
    public string Event { get; set; } = "";
    public DateTime At { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Severity { get; set; } = "warning";
    public string? Subject { get; set; }
    public string? SubjectName { get; set; }

    /// <summary>the watched program that was seen</summary>
    public string? Sighting { get; set; }

    /// <summary>new or ack</summary>
    public string State { get; set; } = "new";
    public string? AckBy { get; set; }
    public DateTime? AckAt { get; set; }

    /// <summary>sent, partial, failed, held (quiet hours) or nobody (nowhere to send it)</summary>
    public string Sent { get; set; } = "sent";
    public string? Why { get; set; }

    /// <summary>the workflow: waiting, approved or dismissed</summary>
    public string? Approval { get; set; }
    public string? ApprovalBy { get; set; }
    public string? Run { get; set; }

    public void Acknowledge(string by, DateTime now)
    {
        State = "ack";
        AckBy = by;
        AckAt = now;
    }
}

public sealed class FiredFile
{
    public List<FiredAlert> Fired { get; set; } = [];
}

/// <summary>what the page sends to add or change an alert. Null leaves it alone</summary>
public sealed record EventRuleForm(
    string? Event = null,
    string? Name = null,
    int? Times = null,
    int? Minutes = null,
    string? Per = null,
    string? Distinct = null,
    List<RuleCondition>? Conditions = null,
    string? Computers = null,
    int? After = null,
    int? Percent = null,
    string? Severity = null,
    List<string>? To = null,
    bool? Quiet = null,
    bool? On = null,
    string? About = null,
    string? AboutName = null,
    string? Workflow = null,
    string? From = null);

public sealed record AckForm(List<string>? Ids);

public sealed record ApprovalForm(string? State, string? Run);

public sealed record LearningForm(int? Days);
