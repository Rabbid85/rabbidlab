using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>one line of the activity log. Change is the id of the AD change it made, for undo</summary>
public sealed record ActivityEntry(
    DateTime At,
    string By,
    string? From,
    string Area,
    string Action,
    string Title,
    string Result,
    string? Detail,
    string? Change = null)
{
    [JsonIgnore]
    public bool IsSignIn => Area == "sign-in";

    [JsonIgnore]
    public bool IsProblem => Result != "ok";
}
