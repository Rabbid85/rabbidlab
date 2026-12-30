using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the parts a scan is made of: ranges, kinds, vendors and the answers it reads</summary>
public sealed class NetworkPartsTests
{
    [Fact]
    public void Ranges_are_ipv4_cidr_of_a_sensible_size()
    {
        var addresses = Cidr.Addresses("10.10.1.0/24");

        Assert.Equal(254, addresses.Count);
        Assert.Equal("10.10.1.1", addresses[0].ToString());
        Assert.Equal("10.10.1.254", addresses[^1].ToString());
        Assert.Equal(254, Cidr.Size("10.10.1.0/24"));
        Assert.Equal(4094, Cidr.Size("10.10.0.0/20"));
        Assert.Equal(2, Cidr.Size("10.10.1.0/30"));
        Assert.Equal("10.10.1.0/24", Cidr.Normal(" 10.10.1.77 / 24 "));
        Assert.True(Cidr.Contains("10.10.1.0/24", "10.10.1.200"));
        Assert.False(Cidr.Contains("10.10.1.0/24", "10.10.2.1"));
        Assert.False(Cidr.Contains("10.10.1.0/24", "fe80::1"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("printer")]
    [InlineData("10.10.1.0")]
    [InlineData("10.10.1.0/")]
    [InlineData("10.10.1.0/24/1")]
    [InlineData("10.0.0.0/8")]
    [InlineData("10.10.1.0/31")]
    [InlineData("fe80::/64")]
    public void What_is_not_a_range_has_no_addresses(string? cidr)
    {
        Assert.Null(Cidr.Normal(cidr));
        Assert.Equal(0, Cidr.Size(cidr!));
        Assert.Empty(Cidr.Addresses(cidr!));
        Assert.False(Cidr.Contains(cidr!, "10.10.1.1"));
    }

    [Theory]
    [InlineData("printer", 255, new[] { 80, 9100 }, "HP")]
    [InlineData("camera", 64, new[] { 80, 554 }, "Reolink")]
    [InlineData("server", 128, new[] { 53, 88, 389, 445 }, "VMware")]
    [InlineData("server", 64, new[] { 443, 902 }, "Dell")]
    [InlineData("pc", 128, new[] { 135, 445 }, "Dell")]
    [InlineData("pc", 128, new int[0], null)]
    [InlineData("nas", 64, new[] { 80, 445, 5000 }, "Dell")]
    [InlineData("nas", 64, new[] { 80 }, "Synology")]
    [InlineData("switch", 64, new[] { 22 }, "Ubiquiti")]
    [InlineData("switch", 255, new[] { 22 }, null)]
    [InlineData("ap", 64, new int[0], "Ruckus Wireless")]
    [InlineData("phone", 64, new int[0], "Apple")]
    [InlineData("phone", 64, new int[0], MacVendors.Private)]
    [InlineData("iot", 64, new[] { 80 }, "Espressif")]
    [InlineData("iot", 64, new[] { 22 }, "Raspberry Pi Trading")]
    [InlineData("unknown", 64, new[] { 80 }, null)]
    public void A_device_is_identified_by_its_ports_ttl_and_vendor(string kind, int ttl, int[] ports, string? vendor)
    {
        var facts = new NetFacts("10.0.0.5") { Ttl = ttl, Ports = [.. ports] };

        Assert.Equal(kind, NetKinds.Classify(facts, vendor).Kind);
    }

    [Theory]
    [InlineData("printer", "HP LaserJet Pro M404")]
    [InlineData("ap", "UniFi AP-AC-Pro")]
    [InlineData("switch", "Cisco IOS Software, C2960")]
    [InlineData("server", "VMware ESXi 8.0.2")]
    public void A_device_is_identified_by_what_it_says_over_snmp(string kind, string description)
    {
        var facts = new NetFacts("10.0.0.5") { Ttl = 64, Ports = [22], SnmpDescr = description };

        Assert.Equal(kind, NetKinds.Classify(facts, "Dell").Kind);
    }

    [Theory]
    [InlineData("iot", "Ring")]
    [InlineData("iot", "Nest Labs")]
    [InlineData("iot", "Amazon")]
    [InlineData("switch", "Routerboard.com")]
    [InlineData("camera", "Axis Communications")]
    [InlineData("unknown", "API ENGINEERING")]
    [InlineData("unknown", "Honest")]
    [InlineData("unknown", "NETWIZ")]
    public void A_vendor_counts_only_by_its_whole_name(string kind, string vendor)
    {
        Assert.Equal(kind, NetKinds.Classify(new NetFacts("10.0.0.5") { Ttl = 64 }, vendor).Kind);
    }

    [Fact]
    public void The_gateway_and_what_devices_knows_come_first()
    {
        var gateway = new NetFacts("10.0.0.1") { Ports = [9100], IsGateway = true };
        var server = new NetFacts("10.0.0.5") { Ports = [445], Os = "Windows Server 2022 Standard" };
        var pc = new NetFacts("10.0.0.6") { Ttl = 64, Os = "Windows 11 Pro" };

        Assert.Equal("router", NetKinds.Classify(gateway, "Ubiquiti").Kind);
        Assert.Equal(("server", "Windows Server 2022 Standard."), NetKinds.Classify(server, "Dell"));
        Assert.Equal(("pc", "Windows 11 Pro."), NetKinds.Classify(pc, "Dell"));
    }

    [Theory]
    [InlineData("dc01", "DNS", "dc01.contoso.com", "OLDNAME", "snmp-name")]
    [InlineData("OLDNAME", "NetBIOS", "10.0.0.5", "OLDNAME", "snmp-name")]
    [InlineData("snmp-name", "SNMP", null, null, "snmp-name.contoso.com")]
    public void Its_name_comes_from_dns_then_netbios_then_snmp(string name, string from, string? dns, string? netBios, string? snmp)
    {
        var facts = new NetFacts("10.0.0.5") { Dns = dns, NetBios = netBios, SnmpName = snmp };

        Assert.Equal(name, facts.Name);
        Assert.Equal(from, facts.NameFrom);
    }

    [Fact]
    public void Vendors_come_from_the_mac_address()
    {
        Assert.Equal("Synology", MacVendors.Find("00:11:32:AB:CD:01"));
        Assert.Equal("Ubiquiti", MacVendors.Find("74-AC-B9-1E-22-01"));
        Assert.Equal("VMware", MacVendors.Find("005056b06414"));
        Assert.Equal(MacVendors.Private, MacVendors.Find("DA:A1:19:00:00:01"));
        Assert.Null(MacVendors.Find(null));
    }

    [Fact]
    public void A_netbios_answer_gives_the_computers_name_and_mac()
    {
        // 56 bytes of header, two names, then the MAC
        var answer = new byte[57 + 2 * 18 + 6];
        answer[56] = 2;
        Encoding.ASCII.GetBytes("CONTOSO        ").CopyTo(answer, 57);
        answer[57 + 16] = 0x80; // a group, so that's the domain
        Encoding.ASCII.GetBytes("DC01           ").CopyTo(answer, 75);
        new byte[] { 0x00, 0x50, 0x56, 0xB0, 0x64, 0x14 }.CopyTo(answer, 93);

        Assert.Equal(("DC01", "00:50:56:B0:64:14"), NetBiosStatus.Read(answer));
        Assert.Equal(("DC01", null), NetBiosStatus.Read(answer[..93]));
        Assert.Equal((null, null), NetBiosStatus.Read(answer[..80]));
        Assert.Equal((null, null), NetBiosStatus.Read([1, 2, 3]));
    }

    [Fact]
    public void The_arp_table_gives_only_real_cards()
    {
        var table = new byte[4 + 4 * 24];
        table[0] = 9; // says more than there is
        AddRow(table, 0, [0x74, 0xAC, 0xB9, 0x1E, 0x22, 0x01], [192, 168, 2, 1], 3);
        AddRow(table, 1, [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF], [192, 168, 2, 255], 4);
        AddRow(table, 2, [0x74, 0xAC, 0xB9, 0x1E, 0x22, 0x02], [192, 168, 2, 2], 2); // no longer valid
        AddRow(table, 3, [0, 0, 0, 0, 0, 0], [192, 168, 2, 3], 3);

        Assert.Equal(new Dictionary<string, string> { ["192.168.2.1"] = "74:AC:B9:1E:22:01" }, ArpTable.Read(table));
        Assert.Empty(ArpTable.Read([]));
    }

    private static void AddRow(byte[] table, int number, byte[] mac, byte[] ip, byte type)
    {
        var at = 4 + number * 24;
        table[at + 4] = 6;
        mac.CopyTo(table, at + 8);
        ip.CopyTo(table, at + 16);
        table[at + 20] = type;
    }

    [Fact]
    public void The_servers_networks_are_named_and_vpns_marked()
    {
        static NetCard Card(string name, string address, int prefix, NetworkInterfaceType type = NetworkInterfaceType.Ethernet) =>
            new(name, $"{name} adapter", type, IPAddress.Parse(address), prefix);

        var networks = ServerNetworks.Find(
        [
            Card("WireGuard Office", "10.8.0.6", 24),
            Card("Ethernet", "192.168.2.10", 24),
            Card("Ethernet", "fe80::1", 64),
            Card("Ethernet 2", "169.254.7.7", 16),
            Card("Ethernet 3", "192.168.2.11", 24),
            Card("Lab", "10.20.30.40", 16),
            Card("Dial-up", "10.9.0.2", 32, NetworkInterfaceType.Ppp),
        ]);

        Assert.Equal(["10.8.0.0/24", "192.168.2.0/24", "10.20.30.0/24"], networks.Select(net => net.Cidr));
        Assert.Equal(["WireGuard Office", "This network", "Network 2"], networks.Select(net => net.Name));
        Assert.Equal([true, false, false], networks.Select(net => net.Vpn));
        Assert.StartsWith("VPN connection on ", networks[0].From);
        Assert.EndsWith("address 10.20.30.40", networks[2].From);
    }

    [Fact]
    public async Task An_open_port_a_shut_one_and_a_banner_are_told_apart()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint) listener.LocalEndpoint).Port;
        var probe = new WindowsNetProbe();

        var isOpen = await probe.Tcp(IPAddress.Loopback, port, CancellationToken.None);
        (await listener.AcceptTcpClientAsync()).Dispose();
        var banner = probe.Banner(IPAddress.Loopback, port, CancellationToken.None);
        using (var client = await listener.AcceptTcpClientAsync())
        {
            await client.GetStream().WriteAsync("SSH-2.0-OpenSSH_9.6\r\nmore"u8.ToArray());
            Assert.Equal("SSH-2.0-OpenSSH_9.6", await banner);
        }
        listener.Stop();
        var afterClosing = await probe.Tcp(IPAddress.Loopback, port, CancellationToken.None);

        Assert.True(isOpen);
        Assert.NotEqual(true, afterClosing);
    }

    [Fact]
    public async Task A_web_page_and_its_certificate_are_read_though_nobody_signed_it()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=nas01.contoso.com", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        using var certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint) listener.LocalEndpoint).Port;
        var probe = new WindowsNetProbe();

        var about = probe.Certificate(IPAddress.Loopback, port, CancellationToken.None);
        await Serve(listener, certificate, "");
        var page = probe.Page(IPAddress.Loopback, port, tls: true, CancellationToken.None);
        await Serve(listener, certificate, "HTTP/1.1 200 OK\r\nContent-Length: 4\r\n\r\nnas1");

        Assert.StartsWith("For nas01.contoso.com, self-signed, until ", await about);
        Assert.Equal("nas1", await page);
    }

    private static async Task Serve(TcpListener listener, X509Certificate2 certificate, string answer)
    {
        using var client = await listener.AcceptTcpClientAsync();
        await using var ssl = new SslStream(client.GetStream());
        await ssl.AuthenticateAsServerAsync(certificate);
        if (answer.Length > 0)
        {
            _ = await ssl.ReadAsync(new byte[4096]);
            await ssl.WriteAsync(Encoding.ASCII.GetBytes(answer));
        }
    }
}
