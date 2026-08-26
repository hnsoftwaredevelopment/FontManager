using FontManager.Core.Models;
using FontManager.Core.Services;
using Xunit;

namespace FontManager.Tests;

public class FontCategoryHeuristicTests
{
    [Theory]
    [InlineData("Consolas Mono", FontCategory.Monospace)]
    [InlineData("Courier Code", FontCategory.Monospace)]
    [InlineData("Webdings", FontCategory.Symbol)]
    [InlineData("Old English Text", FontCategory.Blackletter)]
    [InlineData("Brush Script", FontCategory.Script)]
    [InlineData("Rockwell Slab", FontCategory.SlabSerif)]
    [InlineData("Poster Display", FontCategory.Display)]
    [InlineData("Open Sans", FontCategory.SansSerif)]
    [InlineData("Times New Roman Serif", FontCategory.Serif)]
    [InlineData("A Glitch in Time", FontCategory.Unclassified)]
    public void Suggest_ReturnsExpectedCategory(string familyName, FontCategory expected)
    {
        var result = FontCategoryHeuristic.Suggest(familyName);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Suggest_ReturnsUnclassified_ForEmptyOrWhitespaceName(string? familyName)
    {
        var result = FontCategoryHeuristic.Suggest(familyName!);

        Assert.Equal(FontCategory.Unclassified, result);
    }
}
