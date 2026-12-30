namespace RabbidLab.Server;

/// <summary>ten wrong passwords from one address in ten minutes, then it waits</summary>
public sealed class SignInLimiter(TimeProvider clock) : Limiter(10, clock, byAddress: true)
{
    /// <summary>every try is taken before the password is checked, and only a wrong one stays taken</summary>
    public static async ValueTask<object?> Filter(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var context = invocation.HttpContext;

        // the way back in when everything else is locked, its tries only get slower
        if (AtServer.Here(context))
        {
            return await next(invocation);
        }

        var limiter = context.RequestServices.GetRequiredService<SignInLimiter>();
        var from = CountedAs(context, invocation.Arguments.OfType<SignInForm>().FirstOrDefault());
        if (!limiter.Take(from))
        {
            return SignInAnswers.TooMany();
        }

        var isWrong = false;
        try
        {
            var answer = await next(invocation);
            isWrong = answer is IStatusCodeHttpResult { StatusCode: StatusCodes.Status401Unauthorized };
            return answer;
        }
        finally
        {
            if (!isWrong)
            {
                limiter.GiveBack(from);
            }
        }
    }

    // a browser that signed in as this name before has its own count, so nobody else on the network uses it up
    private static string? CountedAs(HttpContext context, SignInForm? form)
    {
        var address = ActivityLog.Address(context);
        var name = form?.Username?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > SignIn.MaxUsername)
        {
            return address;
        }

        var locks = context.RequestServices.GetRequiredService<SignInLocks>();
        var token = context.Request.Cookies[SignIn.Known];
        var browser = locks.Browser(token, SignInLocks.Key(SignIn.Local, name))
            ?? locks.Browser(token, SignInLocks.Key(SignIn.Directory, name));
        return browser is null ? address : $"browser:{browser}";
    }
}
