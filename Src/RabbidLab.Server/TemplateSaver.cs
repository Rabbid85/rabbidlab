namespace RabbidLab.Server;

/// <summary>saves one thing from a file, with the same checks as when somebody makes it by hand. what this company filled in stays</summary>
public sealed partial class TemplateSaver(
    Jobs jobs,
    Workflows workflows,
    PersonJobs people,
    DeviceScripts scripts,
    DeviceApps apps,
    SoftwareGroups softwareGroups,
    SetupStore setups,
    Imaging imaging,
    DevicePolicies policies,
    DeviceGroups groups,
    Clients clients,
    Roles roles,
    Alerts alerts,
    IDirectoryTools directory,
    InstallerShare share,
    TemplateAnswers answers,
    TimeProvider clock)
{
    /// <summary>why it can't be saved, or what's left to do now that it is</summary>
    public async Task<(string? Problem, string? Note)> Save(TemplateImportRun run, string key, object item)
    {
        var missing = TemplateItems.Needs(run.File, item).Find(need => !IsHere(need));
        if (missing is not null)
        {
            var name = TemplateItems.In(run.File).Find(other => other.Key == missing)!.Name;
            return ($"It needs {name}, which was not imported.", null);
        }

        return item switch
        {
            AlertType type => (SaveAlertType(run, type), null),
            DeviceScript script => (SaveScript(run, script), null),
            DeviceApp app => await SavePackage(run, app),
            SoftwareGroup group => (SaveSoftwareGroup(run, group), null),
            DevicePolicy policy => (SavePolicy(run, policy), null),
            DeviceGroup group => (SaveGroup(run, group), null),
            Setup setup => SaveSetup(run, setup),
            Job job => SaveJob(run, key, job),
            Workflow flow => SaveWorkflow(run, key, flow),
            PersonJob job => (SavePersonJob(run, key, job), null),
            PersonFlow flow => (SavePersonWorkflow(run, flow), null),
            Role role => (SaveRole(run, key, role), null),
            _ => ("It is not something that can be imported.", null),
        };
    }

    private bool IsHere(string key)
    {
        var id = TemplateItems.IdOf(key);
        return TemplateItems.KindOf(key) switch
        {
            "script" => scripts.Find(id) is not null,
            "app" => apps.Find(id) is not null,
            "swgroup" => softwareGroups.Find(id) is not null,
            "policy" => policies.Find(id) is not null,
            "group" => groups.Find(id) is not null,
            "setup" => setups.Find(id) is not null,
            "job" => jobs.Find(id) is not null,
            "pjob" => people.Job(id) is not null,
            _ => false,
        };
    }

    private string? SaveAlertType(TemplateImportRun run, AlertType type)
    {
        var here = alerts.Type(type.Id);
        List<string> to = here?.To is { Count: > 0 } had ? had : [.. run.Answer("alerts")];
        var form = new AlertTypeForm(type.Name, type.After, type.Again, type.Back, to, false);
        return alerts.SaveType(here?.Id, form, type.Id).Problem;
    }

    private string? SaveScript(TemplateImportRun run, DeviceScript script)
    {
        if (AddCategories(script.Categories) is { } wrong)
        {
            return wrong;
        }

        var form = new ScriptForm(
            scripts.Find(script.Id)?.Id,
            script.Name,
            script.About,
            script.Language,
            script.Text,
            script.Minutes,
            script.Categories.Count > 0 ? script.Categories : null);
        var (saved, problem) = scripts.Save(form, run.By, script.Id);
        if (saved is not null && saved.Own != script.Own)
        {
            scripts.SetOwn(saved.Id, script.Own);
        }

        return problem;
    }

    // the ones that aren't here yet
    private string? AddCategories(IEnumerable<string> names)
    {
        var here = scripts.Categories();
        foreach (var name in names.Except(here).ToList())
        {
            if (here.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return $"The script category {name} is written differently here.";
            }

            if (scripts.AddCategory(name) is { } problem)
            {
                return problem;
            }
        }

        return null;
    }

    private (string? Problem, string? Note) SaveSetup(TemplateImportRun run, Setup setup)
    {
        var here = setups.Find(setup.Id);
        var blocks = setups.Blocks();
        var forms = TemplateItems.BlocksOf(run.File, setup).Select(block =>
        {
            var same = blocks.FirstOrDefault(other => string.Equals(other.Name, block.Name, StringComparison.OrdinalIgnoreCase));
            return new ImagingBlockForm(same?.Id, block.Name, block.Steps);
        });
        var image = here?.Image ?? run.Answer("image").FirstOrDefault();
        var form = new ImagingSetupForm(here?.Id, setup.Name, setup.About, [.. forms], image);
        var (saved, problem) = imaging.Save(form, run.By, setup.Id);
        var needsImage = saved is { Image: null } && run.Asked("image", $"setup:{setup.Id}").Any();
        return (problem, needsImage ? "Select its Windows image under Imaging." : null);
    }
}
