namespace RabbidLab.Setup;

/// <summary>Rabbid Lab's rules in Windows Firewall</summary>
internal static class Firewall
{
    private const string Rule = Edition.Name;

    // http.sys takes port 80's traffic in as System, so our program's rule doesn't match it
    private const string Port80Rule = Edition.Name + " (port 80)";

    // the console adds this one, Setup only takes it away
    private const string Port443Rule = Edition.Name + " (port 443)";

    public static void Allow(Choices choices, SetupLog log)
    {
        Delete(Rule, log);
        Delete(Port80Rule, log);
        if (!choices.Firewall)
        {
            log.Write("Windows Firewall was not changed.");
            return;
        }

        var redirects = choices.Redirect && choices.Port != 80;
        var ports = redirects ? $"{choices.Port},80" : choices.Port.ToString();
        var server = ProgramFolder.Server(choices.InstallDir);
        SystemCommand.Run(log, "netsh.exe", $"advfirewall firewall add rule name=\"{Rule}\" dir=in action=allow protocol=TCP localport={ports} "
            + $"program=\"{server}\" profile=domain,private enable=yes description=\"Allows other computers to connect to the Rabbid Lab console.\"");
        log.Write($"Windows Firewall allows inbound TCP port {ports} on domain and private networks.");

        if (redirects && PortUse.UsedBy(80) == PortUse.HttpSys)
        {
            SystemCommand.Run(log, "netsh.exe", $"advfirewall firewall add rule name=\"{Port80Rule}\" dir=in action=allow protocol=TCP localport=80 "
                + "profile=domain,private enable=yes description=\"Allows other computers to reach the Rabbid Lab redirect on port 80, which the Windows HTTP service shares with other web servers.\"");
            log.Write("Port 80 is shared with the Windows HTTP service: Windows Firewall allows inbound TCP port 80 on domain and private networks.");
        }
    }

    public static void RemoveAll(SetupLog log)
    {
        Delete(Rule, log);
        Delete(Port80Rule, log);
        Delete(Port443Rule, log);
    }

    // netsh returns 1 when there is no such rule
    private static void Delete(string rule, SetupLog log) =>
        SystemCommand.Run(log, "netsh.exe", $"advfirewall firewall delete rule name=\"{rule}\"", 0, 1);
}
