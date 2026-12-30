namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    private static BuiltIn[] NetworkScripts =>
    [
        new("flush-dns", "Flush DNS")
        {
            About = "Clears the DNS client cache.",
            Language = DeviceScripts.Command,
            Body = "ipconfig /flushdns",
        },
        new("renew-ip", "Renew the IP address")
        {
            About = "Asks the DHCP server for the address again on each adapter that uses DHCP. Adapters with a static "
                + "address are left alone.",
            Body = """
                $adapters = @(Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=TRUE AND DHCPEnabled=TRUE')
                if (-not $adapters) { 'No network adapter here uses DHCP.'; exit 0 }
                $failed = 0
                foreach ($a in $adapters) {
                    $code = (Invoke-CimMethod -InputObject $a -MethodName RenewDHCPLease).ReturnValue
                    if ($code -eq 0) { "$($a.Description): $((Get-CimInstance -InputObject $a).IPAddress -join ', ')" } else { "$($a.Description): not renewed (code $code)"; $failed++ }
                }
                if ($failed) { exit 1 }
                """,
        },
        new("reset-network", "Reset the network stack")
        {
            About = "Resets Winsock, and TCP/IP where no adapter has a static address. It takes effect after a restart.",
            Body = """
                & netsh.exe winsock reset
                $static = Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=TRUE AND DHCPEnabled=FALSE'
                if ($static) { 'TCP/IP was not reset: this computer has a static address, and a reset would remove it.' } else { & netsh.exe int ip reset }
                'Restart the computer to finish.'
                exit 0
                """,
        },
        new("test-connection", "Test a connection")
        {
            About = "Tests whether the computer can reach an address on a TCP port. The job fails where it cannot. Read-only.",
            Says = "Test the connection to {address}",
            Options =
            [
                Typed("address", "Address", "fs01", "^[A-Za-z0-9._:-]+$"),
                new()
                {
                    Key = "port",
                    Kind = ScriptOptions.Number,
                    Label = "Port",
                    Unit = "",
                    Value = ["445"],
                    Least = 1,
                    Most = 65535,
                },
            ],
            Body = """
                $client = New-Object Net.Sockets.TcpClient
                try {
                    $found = [Net.Dns]::GetHostAddresses($address) | ForEach-Object { "$_" }
                    "$address is $($found -join ', ')"
                    if (-not $client.ConnectAsync($address, $port).Wait(5000)) { throw 'no answer within 5 seconds' }
                    "Port ${port}: reachable"
                } catch {
                    $why = $_.Exception
                    while ($why.InnerException) { $why = $why.InnerException }
                    "Port $port on ${address}: $($why.Message)"
                    exit 1
                } finally { $client.Dispose() }
                """,
        },
        new("network", "Network settings")
        {
            About = "Lists each network adapter with its IP addresses, gateway and DNS servers.",
            Language = DeviceScripts.Command,
            Body = "ipconfig /all",
        },
    ];
}
