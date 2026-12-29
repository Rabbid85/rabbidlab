using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>the folder is where the last command ended up, As "user" runs it as User (DOMAIN\name)</summary>
public sealed record ShellForm(string? Command, string? Folder, string? As = null, string? User = null);

/// <summary>Command line on the Tools tab, it can run anything so every command is logged word for word</summary>
public static class ShellApi
{
    private const int MaxCommand = 4000;
    private const int MaxNote = 200;

    public static void MapShellApi(this WebApplication app) =>
        app.MapPost("/api/clients/{id}/tools/shell", Run);

    private static async Task<IResult> Run(string id, ShellForm form, HttpContext context, Tools tools)
    {
        const string action = "tools.shell";

        var command = form.Command?.Trim() ?? "";
        if (command.Length is 0 or > MaxCommand)
        {
            return Results.BadRequest(new { error = $"Enter a command of up to {MaxCommand:N0} characters." });
        }

        var asUser = form.As == "user";
        var user = asUser ? Short(form.User, 256) : null;
        var runAs = asUser ? $" as {user ?? "the signed-in user"}" : "";
        var order = new AccountOrder
        {
            Action = AccountOrder.Shell,
            Query = command,
            Name = Short(form.Folder, 260),
            Space = asUser ? "user" : null,
            FullName = user,
        };

        var computer = tools.On(id, context, asUser ? Tool.ShellAsUser : Tool.Shell);
        var (answer, refused) = await computer.Change(order, why =>
            computer.LogFailure(action, $"Could not run a command on {computer.Name}{runAs}", $"{command} ({why})"));
        if (refused is not null)
        {
            return refused;
        }

        computer.Log(action, $"Ran a command on {computer.Name}{runAs}", command);
        computer.Note($"Command run{runAs}", command.Length > MaxNote ? command[..MaxNote] + "…" : command);
        return Results.Ok(new
        {
            output = answer!.Detail ?? "",
            folder = answer.State,
            exit = answer.Exit,
            warning = answer.Warning,
        });
    }

    // null when blank or longer than Windows allows
    private static string? Short(string? text, int max) =>
        text?.Trim() is { Length: > 0 } trimmed && trimmed.Length <= max ? trimmed : null;
}
