namespace RabbidLab.Server;

/// <summary>makes people.json the first time, with the jobs everybody starts with</summary>
public static partial class PeopleStart
{
    private const string Close = "close-account";
    private const string Remove = "remove-access";
    private const string Delete = "delete-account";
    private const string Create = "create-user";

    private const string CloseName = "Close the account";
    private const string RemoveName = "Remove access";
    private const string DeleteName = "Delete the account";

    private const string Offboard = "offboard";
    private const string OffboardName = "Offboard a user";
    private const string OffboardNote = "Offboarded {Last day} by {Started by}.";

    public static void Make(IServiceProvider services)
    {
        var store = services.GetRequiredService<PersonJobs>();
        if (store.File.Exists)
        {
            return;
        }

        var file = FromBefore(services.GetRequiredService<DataFolder>());
        AddStarters(file, services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
        file.Plans = [.. file.Plans.OrderBy(plan => plan.Made)];
        lock (store.File.Gate)
        {
            store.File.Save(file);
        }
    }

    private static void AddStarters(PeopleFile file, DateTime now)
    {
        file.Jobs.AddRange([CloseJob(), RemoveJob(), DeleteJob()]);
        file.Flows.Add(new PersonFlow
        {
            Id = Offboard,
            Name = OffboardName,
            When = PersonJobs.Last,
            Changed = now,
            Jobs =
            [
                new PersonFlowJob { Job = Close },
                new PersonFlowJob { Job = Remove, Days = 7 },
                new PersonFlowJob { Job = Delete, Days = 90 },
            ],
        });

        // they already set up new users their own way
        if (!file.Flows.Exists(flow => flow.When == PersonJobs.First))
        {
            file.Jobs.Add(CreateJob());
            file.Flows.Add(new PersonFlow
            {
                Id = "onboard",
                Name = "Onboard a new user",
                When = PersonJobs.First,
                Changed = now,
                Jobs = [new PersonFlowJob { Job = Create }],
            });
        }

        // the imported ones have their own date
        foreach (var job in file.Jobs.Where(job => job.Changed == default))
        {
            job.Changed = now;
        }
    }

    private static PersonJob CloseJob() => new()
    {
        Id = Close,
        Name = CloseName,
        About = "Blocks sign-in, hands over their direct reports and tells their manager.",
        Goon = true,
        Steps =
        [
            Step("disable"),
            Step("password", ("change", "no")),
            Step("signout"),
            Step("hide"),
            Step("reports", ("to", "{Manager}")),
            Step("contact"),
            Step("note", ("text", OffboardNote)),
            Step("email", ("to", "{Manager}"), ("about", PersonSteps.Finished)),
        ],
    };

    private static PersonJob RemoveJob() => new()
    {
        Id = Remove,
        Name = RemoveName,
        About = "Takes the user out of their groups and moves the account and the home folder away.",
        Goon = true,
        Steps = [Step("ungroup"), Step("move"), Step("computers"), Step("archive")],
    };

    private static PersonJob DeleteJob() => new()
    {
        Id = Delete,
        Name = DeleteName,
        About = "Deletes the archived home folder and the account.",
        Goon = true,
        Steps = [Step("purge"), Step("delete")],
    };

    private static PersonJob CreateJob() => new()
    {
        Id = Create,
        Name = "Create a new user",
        About = "Makes the account and fills in who they are.",
        Fields =
        [
            new PersonField { Label = "First name", Required = true },
            new PersonField { Label = "Last name", Required = true },
            new PersonField { Label = "Job title" },
            new PersonField { Label = "Department" },
            new PersonField { Label = "Manager", Kind = "user" },
        ],
        Steps =
        [
            Step("create", ("name", "{First name} {Last name}"), ("logon", "{First name}.{Last name}")),
            Step("props", ("title", "{Job title}"), ("department", "{Department}")),
            Step("manager", ("manager", "{Manager}")),
        ],
    };

    private static PersonStep Step(string kind, params (string Key, string Value)[] values) => new()
    {
        Kind = kind,
        Values = values.ToDictionary(value => value.Key, value => value.Value),
    };
}
