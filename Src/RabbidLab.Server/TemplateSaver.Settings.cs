using System.DirectoryServices.Protocols;

namespace RabbidLab.Server;

public sealed partial class TemplateSaver
{
    /// <summary>jobs that name no OU or share use the one under Settings, Active Directory. fills in the ones that are empty and gives back what went wrong</summary>
    public async Task<IReadOnlyList<string>> SaveSettings(TemplateImportRun run, IReadOnlySet<string> keys)
    {
        List<string> problems = [];
        await Set("newou", answer => directory.SetNewPlace("users", answer[0], CancellationToken.None));
        await Set("leavers", answer => directory.SetNewPlace("leavers", answer[0], CancellationToken.None));
        await Set("member", answer => directory.SetNewUserGroups(answer, CancellationToken.None));
        await Set("archive", answer =>
        {
            directory.SetArchiveShare(answer[0]);
            return Task.CompletedTask;
        });
        return problems;

        async Task Set(string question, Func<IReadOnlyList<string>, Task> set)
        {
            var answer = run.Answer(question);
            var places = keys.SelectMany(key => run.Asked(question, key)).Where(place => place.Value is null);
            if (answer.Count == 0 || places.All(place => answers.Has(run.Compared, question, place)))
            {
                return;
            }

            try
            {
                await set(answer);
            }
            catch (Exception problem) when (IsExpected(problem))
            {
                problems.Add($"{TemplateQuestions.Labels[question]} was not saved. {problem.Message}");
            }
        }
    }

    private static bool IsExpected(Exception problem) => problem
        is ToolProblem
        or DirectoryProblem
        or LdapRefused
        or DirectoryException
        or IOException
        or InvalidOperationException;
}
