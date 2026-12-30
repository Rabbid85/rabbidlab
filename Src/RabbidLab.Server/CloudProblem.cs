namespace RabbidLab.Server;

/// <summary>what went wrong with Microsoft, in words for the page</summary>
public class CloudProblem(string message) : Exception(message);

/// <summary>no answer, or one nobody can read</summary>
public sealed class CloudUnreachable(string why) : CloudProblem($"Could not reach Microsoft: {why}");
