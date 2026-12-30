using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>what a company fills in when it imports a file, because the answer is different everywhere</summary>
public static partial class TemplateQuestions
{
    /// <summary>every question, in the order they are asked</summary>
    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
    {
        ["newou"] = "OU for new users",
        ["member"] = "Groups every new user joins",
        ["leavers"] = "OU for offboarded users",
        ["archive"] = "Share for archived home folders",
        ["moveou"] = "OU that jobs move users to",
        ["groups"] = "Groups that jobs add users to",
        ["keep"] = "Groups that jobs keep users in",
        ["people"] = "People that jobs email or set as manager",
        ["like"] = "User that new users are copied from",
        ["home"] = "Share for home folders",
        ["company"] = "Company name",
        ["choices"] = "OUs and groups to choose from in a job",
        ["computers"] = "Computers that jobs and workflows name one by one",
        ["ranges"] = "Network ranges to scan",
        ["share"] = "Share for the installers",
        ["image"] = "Windows image to install",
        ["scope"] = "OUs that a role works in",
        ["alerts"] = "Who gets the alerts",
    };

    // the values of a step that belong to one company, as kind.value, and what is asked instead
    private static readonly Dictionary<string, string> StepValues = new()
    {
        ["create.ou"] = "newou",
        ["create.template"] = "like",
        ["move.ou"] = "moveou",
        ["groups.groups"] = "groups",
        ["ungroup.keep"] = "keep",
        ["manager.manager"] = "people",
        ["reports.to"] = "people",
        ["email.to"] = "people",
        ["home.path"] = "home",
        ["archive.to"] = "archive",
        ["props.company"] = "company",
    };

    /// <summary>the question a value of a step turns into, or null</summary>
    public static string? ForValue(string kind, string value) => StepValues.GetValueOrDefault($"{kind}.{value}");

    /// <summary>is a line just {Manager} or another field, those stay because they're filled in per person</summary>
    public static bool IsField(string line) => OnlyAField().IsMatch(line);

    /// <summary>an OU, a group or a share, so nothing another company has</summary>
    public static bool IsOurs(string text) => PersonSteps.IsDn(text) || text.TrimStart().StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>does a value of a step take one line per group</summary>
    public static bool TakesMany(string value) => value is "groups" or "keep";

    /// <summary>is there really something in the file that this question can be about</summary>
    public static bool Fits(object? item, string question, TemplatePlace place) => item switch
    {
        PersonJob job => question == "choices" ? job.Fields.Count(field => field.Label == place.Name) == 1 : FitsStep(job, question, place),
        Job job when question == "ranges" => StepAt(job.Steps, place)?.Scan is not null,
        Job or Workflow => question == "computers",
        DeviceApp => question == "share",
        Setup => question == "image",
        Role => question == "scope",
        AlertType => question == "alerts",
        _ => false,
    };

    /// <summary>can the thing not be made without an answer</summary>
    public static bool IsNeeded(object item, string question, TemplatePlace place)
    {
        if (question is "ranges" or "share" or "scope" or "home" or "groups")
        {
            return true;
        }

        if (item is not PersonJob job)
        {
            return false;
        }

        if (question == "choices")
        {
            return job.Fields.First(field => field.Label == place.Name).Choices.Count == 0;
        }

        // an email needs somebody to go to
        var step = StepAt(job.Steps, place);
        return question == "people" && place.Value == "to" && step?.Kind == "email" && string.IsNullOrEmpty(step.Values.GetValueOrDefault("to"));
    }

    private static bool FitsStep(PersonJob job, string question, TemplatePlace place)
    {
        if (StepAt(job.Steps, place) is not { } step)
        {
            return false;
        }

        // no value means it comes from the settings of Active Directory
        return place.Value is null
            ? question is "newou" or "member" or "leavers" or "archive"
            : ForValue(step.Kind, place.Value) == question;
    }

    private static T? StepAt<T>(List<T> steps, TemplatePlace place) where T : class =>
        place.Step is { } number && number >= 0 && number < steps.Count ? steps[number] : null;

    [GeneratedRegex(@"^\{[^{}]+\}$")]
    private static partial Regex OnlyAField();
}
