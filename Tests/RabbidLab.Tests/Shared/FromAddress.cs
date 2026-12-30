using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace RabbidLab.Tests;

/// <summary>makes requests come from another computer, a test server has no address for them</summary>
internal sealed class FromAddress(Func<IPAddress?> address) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((HttpContext context, RequestDelegate rest) =>
        {
            context.Connection.RemoteIpAddress = address() ?? context.Connection.RemoteIpAddress;
            return rest(context);
        });
        next(app);
    };
}
