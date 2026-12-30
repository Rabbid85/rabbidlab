using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>one line of the activity log. Change is the id of the AD change it made, Target is what it was about</summary>
public sealed record ActivityEntry(
    DateTime At,
    string By,
    string? From,
    string Area,
    string Action,
    string Title,
    string Result,
    string? Detail,
    string? Change = null,
    string? Target = null)
{
    public const string ThisServer = "This server";

    [JsonIgnore]
    public bool IsSignIn => Area == "sign-in";

    [JsonIgnore]
    public bool IsProblem => Result != "ok";
}
