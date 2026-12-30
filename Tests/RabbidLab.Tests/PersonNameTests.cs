using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class PersonNameTests
{
    [Theory]
    [InlineData("anthony", "Anthony")]
    [InlineData("sam.reed", "Sam.Reed")]
    [InlineData(@"CONTOSO\sam", @"CONTOSO\Sam")]
    [InlineData("McKenzie", "McKenzie")]
    [InlineData("sam@contoso.com", "sam@contoso.com")]
    [InlineData("Unknown user from 192.0.2.7", "Unknown user from 192.0.2.7")]
    [InlineData("", "")]
    public void A_name_starts_with_a_capital(string kept, string shown) => Assert.Equal(shown, PersonName.Shown(kept));
}
