namespace RabbidLab.Server;

// errors the clients ran into
public sealed partial class Clients
{
    public const int MostProblems = 50;
    public const int MostProblemsAtOnce = 20;
    public const int MostProblemText = 300;

    private const int MostAreaText = 40;

    public void AddProblems(string id, IEnumerable<ProblemForm> sent) => Change(id, client =>
    {
        var problems = client.Problems ?? [];
        foreach (var form in sent.OfType<ProblemForm>().Take(MostProblemsAtOnce))
        {
            AddProblem(problems, form);
        }
        client.Problems = [.. problems.OrderByDescending(p => p.At).Take(MostProblems)];
    });

    public Client? ClearProblems(string id) => Change(id, client => client.Problems = null);

    private void AddProblem(List<ClientProblem> problems, ProblemForm form)
    {
        var message = form.Message?.Trim() ?? "";
        if (message.Length == 0)
        {
            return;
        }

        message = message[..Math.Min(message.Length, MostProblemText)];
        var area = form.Area?.Trim() is { Length: > 0 } said ? said[..Math.Min(said.Length, MostAreaText)] : "client";
        var count = Math.Clamp(form.Count, 1, 100_000);

        // the computer's clock can be ahead of ours
        var at = SentTime.Read(form.At) is { } sentAt && sentAt < Now ? sentAt : Now;

        var same = problems.Find(p => p.Area == area && p.Message == message);
        if (same is null)
        {
            problems.Add(new ClientProblem { Area = area, Message = message, First = at, At = at, Count = count });
            return;
        }

        same.Count = (int) Math.Min(int.MaxValue, (long) same.Count + count);
        same.At = at > same.At ? at : same.At;
    }
}
