using Everest.Api.Imports;

namespace Everest.Api.Tests;

public class ImportParsingTests
{
    [Theory]
    [InlineData("سوريا", "SY")]
    [InlineData("سورية", "SY")]
    [InlineData("سوري", "SY")]
    [InlineData(" Syrian ", "SY")]
    [InlineData("Suriyeli", "SY")]
    [InlineData("عراقي", "IQ")]
    [InlineData("Irak", "IQ")]
    [InlineData("إيران", "IR")]
    [InlineData("jo", "JO")]
    [InlineData("Türkiye", "TR")]
    [InlineData("Atlantis", null)]
    [InlineData("", null)]
    public void Nationality_gives_the_country(string nationality, string? country) =>
        Assert.Equal(country, Nationalities.CountryOf(nationality));

    [Theory]
    [InlineData("2004-03-14", 2004, 3, 14)]
    [InlineData("14/03/2004", 2004, 3, 14)]
    [InlineData("4.3.2004", 2004, 3, 4)]
    [InlineData("38060", 2004, 3, 14)]
    public void Dates_are_read_day_first(string text, int y, int m, int d) =>
        Assert.Equal(new DateOnly(y, m, d), XlsxReader.ParseDate(text));

    [Theory]
    [InlineData("2004-13-01")]
    [InlineData("soon")]
    [InlineData("0")]
    public void Unreadable_dates_are_null(string text) => Assert.Null(XlsxReader.ParseDate(text));
}
