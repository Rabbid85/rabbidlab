namespace RabbidLab.Server;

/// <summary>something people should read, sent to the page with this status</summary>
public sealed class ToolProblem(string message, int status = StatusCodes.Status400BadRequest) : Exception(message)
{
    public int Status { get; } = status;
}
