using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>puts fakes in place of what Rabbid Lab uses</summary>
internal static class TestServices
{
    public static void Swap<T>(this IServiceCollection services, T fake)
        where T : class
    {
        services.RemoveAll<T>();
        services.AddSingleton(fake);
    }

    public static void RemoveWorkers(this IServiceCollection services, params Type[] workers)
    {
        foreach (var worker in services.Where(service => workers.Contains(service.ImplementationType)).ToList())
        {
            services.Remove(worker);
        }
    }

    /// <summary>every directory page on the domain in App.Ldap, not only Users and computers</summary>
    public static void UseRealTools(this IServiceCollection services)
    {
        services.RemoveAll<IDirectoryTools>();
        services.AddSingleton<IDirectoryTools>(provider => provider.GetRequiredService<DirectoryTools>());
    }

    /// <summary>the real directory tools, that never sign in as this computer</summary>
    public static DirectoryTools ToolsOn(this IServiceProvider services, LdapOpener? opener) => new(
        services.GetRequiredService<DataFolder>(),
        services.GetRequiredService<SettingsStore>(),
        services.GetRequiredService<Accounts>(),
        services.GetRequiredService<IDomainFinder>(),
        opener)
    {
        AsComputer = null,
    };
}
