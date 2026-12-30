using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class GpoSecurityRowsTests
{
    [Theory]
    [InlineData(
        "<Account><Name>ClearTextPassword</Name><SettingBoolean>false</SettingBoolean><Type>Password</Type></Account>",
        "Account Policies › Password Policy", "Disabled")]
    [InlineData(
        "<UserRightsAssignment><Name>SeShutdownPrivilege</Name><Member><Name>CONTOSO\\Ops</Name></Member><Member><SID>S-1-5-32-544</SID>"
            + "</Member></UserRightsAssignment>",
        "Local Policies › User Rights Assignment",
        "CONTOSO\\Ops, S-1-5-32-544")]
    [InlineData(
        "<UserRightsAssignment><Name>SeShutdownPrivilege</Name></UserRightsAssignment>",
        "Local Policies › User Rights Assignment",
        "No accounts")]
    [InlineData(
        "<SecurityOptions><KeyName>MACHINE\\System\\X\\LmCompat</KeyName><Display><Name>LAN Manager level</Name>"
            + "<DisplayNumber>5</DisplayNumber><Units>days</Units></Display></SecurityOptions>",
        "Local Policies › Security Options",
        "5 days")]
    [InlineData(
        "<SecurityOptions><KeyName>MACHINE\\X\\LmCompat</KeyName><SettingNumber>1</SettingNumber></SecurityOptions>",
        "Local Policies › Security Options",
        "Enabled")]
    [InlineData(
        "<Audit><Name>AuditLogonEvents</Name><SuccessAttempts>true</SuccessAttempts><FailureAttempts>true</FailureAttempts></Audit>",
        "Local Policies › Audit Policy", "Success, Failure")]
    [InlineData(
        "<AuditSetting><SubcategoryName>Logon</SubcategoryName><SettingValue>2</SettingValue></AuditSetting>",
        "Advanced Audit Policy",
        "Failure")]
    [InlineData("<SystemServices><Name>Spooler</Name><StartupMode>Disabled</StartupMode></SystemServices>", "System Services", "Disabled")]
    [InlineData(
        "<EventLog><Name>MaximumLogSize</Name><Log>Security</Log><SettingNumber>4096</SettingNumber></EventLog>",
        "Event Log",
        "4096")]
    [InlineData("<File><Path>%SystemRoot%</Path></File>", "File System", "Permissions set")]
    public void Each_kind_of_security_setting_gets_its_place_and_value(string setting, string place, string value)
    {
        var row = Assert.Single(Read(setting));
        Assert.Equal($"Security Settings › {place}", row.Area);
        Assert.Equal(value, row.Value);
    }

    [Fact]
    public void Settings_are_named_as_in_the_Group_Policy_editor()
    {
        Assert.Equal(
            "Shut down the system",
            Read("<UserRightsAssignment><Name>SeShutdownPrivilege</Name></UserRightsAssignment>").Single().Name);
        Assert.Equal("Audit logon events", Read("<Audit><Name>AuditLogonEvents</Name></Audit>").Single().Name);
        Assert.Equal("LmCompat", Read("<SecurityOptions><KeyName>MACHINE\\X\\LmCompat</KeyName></SecurityOptions>").Single().Name);
        Assert.Equal(
            "Security log: Maximum log size",
            Read("<EventLog><Name>MaximumLogSize</Name><Log>Security</Log></EventLog>").Single().Name);
    }

    private static IReadOnlyList<GpoSetting> Read(string setting) => GpoReports.Parse("{X}", $"""
        <GPO xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Computer><ExtensionData><Extension xsi:type="SecuritySettings">{setting}</Extension></ExtensionData></Computer>
        </GPO>
        """).Computer;
}
