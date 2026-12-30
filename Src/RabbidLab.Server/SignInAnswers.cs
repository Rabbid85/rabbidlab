namespace RabbidLab.Server;

/// <summary>what the sign-in page is told when it isn't going any further</summary>
internal static class SignInAnswers
{
    /// <summary>again sends the page back to the username and password</summary>
    public static IResult Again(string error = "Sign in again.") => Results.BadRequest(new { error, again = true });

    public static IResult TimedOut() => Again("The sign-in timed out. Sign in again.");

    public static IResult Wrong(string error) => Results.Json(new { error }, statusCode: StatusCodes.Status401Unauthorized);

    public static IResult LockedOut(string name) =>
        Results.Json(new { error = LockedText(name), locked = true }, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>the page counts the seconds down</summary>
    public static IResult TooSoon(int seconds, bool locked) =>
        Results.Json(
            new { error = $"Too many incorrect passwords. Try again in {WaitWords(seconds)}.", wait = seconds, locked },
            statusCode: StatusCodes.Status429TooManyRequests);

    public static IResult TooMany() =>
        Results.Json(
            new { error = "Too many incorrect passwords from this computer. Wait a few minutes, then try again." },
            statusCode: StatusCodes.Status429TooManyRequests);

    public static IResult TooManyCodes() =>
        Results.Json(new { error = MfaApi.TooMany }, statusCode: StatusCodes.Status429TooManyRequests);

    public static IResult NoRole() =>
        Access.Forbidden($"Your account is not assigned to a role in {Product.Title}. Ask an administrator to add you to a role.");

    public static IResult AlreadySetUp() => Results.Conflict(new { error = Accounts.AlreadySetUp });

    /// <summary>the same for a name that isn't an account, and no number because the domain's own may be lower</summary>
    public static string LockedText(string name) =>
        $"{name} is locked out after too many incorrect passwords. An administrator must unlock it.";

    private static string WaitWords(int seconds)
    {
        if (seconds < 60)
        {
            return seconds == 1 ? "1 second" : $"{seconds} seconds";
        }

        var minutes = (seconds + 59) / 60;
        return minutes == 1 ? "1 minute" : $"{minutes} minutes";
    }
}
