using SessionDeck.Core;

namespace SessionDeck.Tests;

public class LookTests
{
    public static IEnumerable<object[]> Ids => Look.All.Select(l => new object[] { l.Id });

    [Theory, MemberData(nameof(Ids))]
    public void Text_is_readable_in_every_theme(string id)
    {
        var look = Look.Find(id);
        Assert.Equal(16, look.Ansi.Length);
        foreach (var ink in new[] { look.Ink, look.Ink2, look.Ink3, look.Warning })
        {
            Assert.True(Look.Contrast(ink, look.Side) >= 4.5, $"{ink:X6} on the side bar: {Look.Contrast(ink, look.Side):0.0}");
            Assert.True(Look.Contrast(ink, look.Back) >= 4.5, $"{ink:X6} on the background: {Look.Contrast(ink, look.Back):0.0}");
        }
        Assert.True(Look.Contrast(look.Ink3, look.Chosen) >= 3.4, $"on the chosen row: {Look.Contrast(look.Ink3, look.Chosen):0.0}");
        Assert.True(Look.Contrast(look.BadgeInk, look.Badge) >= 4.5, $"badge: {Look.Contrast(look.BadgeInk, look.Badge):0.0}");
        foreach (var color in look.Ansi.Where((_, i) => i is not (0 or 8)))
            Assert.True(Look.Contrast(color, look.Back) >= 4.5, $"{color:X6} in the terminal: {Look.Contrast(color, look.Back):0.0}");
        Assert.True(Look.Contrast(look.Ansi[8], look.Back) >= 3, $"dim text: {Look.Contrast(look.Ansi[8], look.Back):0.0}");
        Assert.True(Look.Contrast(look.Ansi[15], look.Ansi[8]) >= 3.5, $"highlighted text: {Look.Contrast(look.Ansi[15], look.Ansi[8]):0.0}");
    }

    [Fact]
    public void Unknown_theme_falls_back_to_the_default() => Assert.Equal("midnight", Look.Find("gone").Id);

    [Fact]
    public void Default_theme_keeps_the_original_colors()
    {
        var look = Look.Find(null);
        Assert.Equal(new uint[] { 0x14161B, 0x1A1D24, 0x21252E, 0x252A34, 0x2C3342, 0x2A2F3A, 0xE7E9EE, 0xA4AABA, 0x7F8697, 0x6E9BFF },
            new[] { look.Back, look.Side, look.Raised, look.Hover, look.Chosen, look.Line, look.Ink, look.Ink2, look.Ink3, look.Accent });
    }

    [Fact]
    public void Themes_have_unique_ids() => Assert.Equal(Look.All.Count, Look.All.Select(l => l.Id).Distinct().Count());
}
