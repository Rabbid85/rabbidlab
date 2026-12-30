using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class BrandTests : AppTests
{
    private static readonly string Png = "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]);

    [Fact]
    public void A_name_icon_and_accent_that_fit_are_saved_and_empty_ones_clear()
    {
        var settings = new ConsoleSettings();

        Assert.Null(Brand.Problem(new BrandForm("  North Lab  ", Png, "#3d7fe6")));

        Brand.Apply(settings, new BrandForm("  North Lab  ", Png, "#3d7fe6"));
        var set = (settings.LabName, settings.LabIcon, settings.Accent);
        Brand.Apply(settings, new BrandForm(null, "", null));
        var iconGone = (settings.LabName, settings.LabIcon, settings.Accent);
        Brand.Apply(settings, new BrandForm("", null, ""));

        Assert.Equal(("North Lab", Png, "#3D7FE6"), set);
        Assert.Equal(("North Lab", (string?) null, "#3D7FE6"), iconGone);
        Assert.Null(settings.LabName);
        Assert.Null(settings.Accent);
    }

    [Fact]
    public void The_name_on_peoples_computers_is_saved_apart_from_the_lab_name_and_an_empty_one_clears()
    {
        var settings = new ConsoleSettings { LabName = "North Lab" };

        Assert.Null(Brand.Problem(new BrandForm(null, null, null, ClientName: "  Contoso  ")));

        Brand.Apply(settings, new BrandForm(null, null, null, ClientName: "  Contoso  "));
        var set = (settings.LabName, settings.ClientName, JsonSerializer.SerializeToElement(Brand.Read(settings)).Text("clientName"));
        Brand.Apply(settings, new BrandForm(null, null, null, ClientName: ""));

        Assert.Equal(("North Lab", "Contoso", "Contoso"), set);
        Assert.Null(settings.ClientName);
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, ClientName: "A name far too long for every computer in the place")));
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, ClientName: "Two\nlines")));
    }

    [Theory]
    [InlineData("A name far too long for the top bar of anyone's lab", null, null)]
    [InlineData("Two\nlines", null, null)]
    [InlineData(null, "data:image/gif;base64,R0lGOD", null)]
    [InlineData(null, "data:image/png;base64,not base64!", null)]
    [InlineData(null, null, "orange")]
    [InlineData(null, null, "#12345")]
    public void Anything_else_is_refused(string? name, string? icon, string? accent) =>
        Assert.NotNull(Brand.Problem(new BrandForm(name, icon, accent)));

    [Fact]
    public void A_tagline_keeps_its_tags_and_an_empty_one_puts_Lab_console_back()
    {
        var settings = new ConsoleSettings();

        Assert.Null(Brand.Problem(new BrandForm(null, null, null, "  {name} on {hostname} · {role}  ")));

        Brand.Apply(settings, new BrandForm(null, null, null, "  {name} on {hostname} · {role}  "));
        var set = settings.LabTagline;
        Brand.Apply(settings, new BrandForm(null, null, null, ""));

        Assert.Equal("{name} on {hostname} · {role}", set);
        Assert.Null(settings.LabTagline);
    }

    [Theory]
    [InlineData("{password} is shown here")]
    [InlineData("Hi {UserName}")]
    [InlineData("A tagline that goes on and on far past what fits under the name")]
    [InlineData("Two\nlines")]
    public void A_tagline_with_an_unknown_tag_or_too_long_is_refused(string tagline) =>
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, tagline)));

    [Fact]
    public void The_sign_in_background_is_saved_and_an_empty_one_puts_squares_back()
    {
        var settings = new ConsoleSettings();
        string Look() => JsonSerializer.SerializeToElement(Brand.Read(settings)).Text("background");

        var fresh = Look();
        Assert.Null(Brand.Problem(new BrandForm(null, null, null, Background: "bubbles")));

        Brand.Apply(settings, new BrandForm(null, null, null, Background: "bubbles"));
        var set = Look();
        Brand.Apply(settings, new BrandForm("North Lab", null, null));
        var kept = Look();
        Brand.Apply(settings, new BrandForm(null, null, null, Background: ""));

        Assert.Equal("squares", fresh);
        Assert.Equal("bubbles", set);
        Assert.Equal("bubbles", kept);
        Assert.Equal("squares", Look());
    }

    [Fact]
    public void A_background_picked_before_it_left_the_list_shows_as_squares()
    {
        var settings = new ConsoleSettings { SignInBackground = "rain" };

        Assert.Equal("squares", JsonSerializer.SerializeToElement(Brand.Read(settings)).Text("background"));
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, Background: "rain")));
    }

    [Theory]
    [InlineData("matrix")]
    [InlineData("Squares")]
    [InlineData("../tiles")]
    public void A_sign_in_background_not_on_the_list_is_refused(string background) =>
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, Background: background)));

    [Fact]
    public async Task The_look_is_still_there_after_a_restart_such_as_an_update_and_the_sign_in_page_is_given_it()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/brand", new { accent = "#1FA3A8" }).Ok();
        await admin.PostAsJsonAsync("/api/brand", new { name = "North Lab" }).Ok();
        await admin.PostAsJsonAsync("/api/update/settings", new { automatic = false }).Ok();

        Restart();
        var signedIn = await (await App.SignedIn()).GetJson("/api/brand");
        var signInPage = await App.Page().GetJson("/api/signin");

        Assert.Equal("#1FA3A8", signedIn.Text("accent"));
        Assert.Equal("North Lab", signedIn.Text("name"));
        Assert.Equal("#1FA3A8", signInPage.GetProperty("brand").Text("accent"));
        Assert.False(App.Services.GetRequiredService<SettingsStore>().Current.AutomaticUpdates);
    }

    [Fact]
    public void An_icon_over_256_KB_is_refused()
    {
        Assert.Null(Brand.Problem(IconOf(256 * 1024)));
        Assert.Contains("256 KB", Brand.Problem(IconOf((256 * 1024) + 1)));

        static BrandForm IconOf(int bytes) => new(null, "data:image/png;base64," + Convert.ToBase64String(new byte[bytes]), null);
    }

    [Fact]
    public void The_sign_in_card_starts_whole_and_its_settings_are_saved()
    {
        var settings = new ConsoleSettings();
        var start = JsonSerializer.SerializeToElement(Brand.Read(settings));
        var quotes = new[] { new SignInQuote("  Ship it.  ", "  Avery  "), new SignInQuote("Change one thing at a time.", " ") };
        var form = new BrandForm(null, null, null, Card: "open", Size: "largest", Quote: "day", QuoteKind: "own", Quotes: quotes);

        Assert.Null(Brand.Problem(form));

        Brand.Apply(settings, form);
        var after = JsonSerializer.SerializeToElement(Brand.Read(settings));

        Assert.Equal(("whole", "larger", "visit", "motivational"), Card(start));
        Assert.Equal(("open", "largest", "day", "own"), Card(after));
        Assert.Equal([new SignInQuote("Ship it.", "Avery"), new SignInQuote("Change one thing at a time.", null)], settings.SignInQuotes);
    }

    [Fact]
    public void A_sign_in_card_that_left_the_list_shows_as_the_whole_card()
    {
        var read = JsonSerializer.SerializeToElement(Brand.Read(new ConsoleSettings { SignInCard = "split" }));

        Assert.Equal("whole", read.Text("card"));
    }

    [Fact]
    public void Sign_in_settings_outside_the_lists_are_refused()
    {
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, Card: "round")));
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, Size: "huge")));
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, Quote: "hourly")));
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, QuoteKind: "sad")));
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, Quotes: [new SignInQuote("Two\nlines", null)])));
        Assert.NotNull(
            Brand.Problem(new BrandForm(null, null, null, Quotes: [new SignInQuote(new string('a', Brand.QuoteLength + 1), null)])));
        Assert.NotNull(Brand.Problem(
            new BrandForm(null, null, null, Quotes: Enumerable.Repeat(new SignInQuote("Hi.", null), Brand.QuoteCount + 1).ToList())));
    }

    [Fact]
    public void The_labs_look_is_kept_as_sent_and_an_empty_one_clears_it()
    {
        var settings = new ConsoleSettings();
        var look = JsonSerializer.SerializeToElement(new { theme = "slate", toast = new { type = "deck" } });

        Assert.Null(Brand.Problem(new BrandForm(null, null, null, Look: look)));

        Brand.Apply(settings, new BrandForm(null, null, null, Look: look));
        var kept = JsonSerializer.SerializeToElement(Brand.Read(settings)).GetProperty("look");
        Brand.Apply(settings, new BrandForm(null, null, null, Look: JsonSerializer.SerializeToElement(new { })));

        Assert.Equal("slate", kept.Text("theme"));
        Assert.Equal("deck", kept.GetProperty("toast").Text("type"));
        Assert.Null(settings.LabLook);
        Assert.NotNull(Brand.Problem(new BrandForm(null, null, null, Look: JsonSerializer.SerializeToElement("not an object"))));
    }

    private static (string Card, string Size, string Quote, string Kind) Card(JsonElement brand) =>
        (brand.Text("card"), brand.Text("size"), brand.Text("quote"), brand.Text("quoteKind"));
}
