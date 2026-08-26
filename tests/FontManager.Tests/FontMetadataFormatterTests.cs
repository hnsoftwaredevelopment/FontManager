using FontManager.Core.Services;
using Xunit;

namespace FontManager.Tests;

public class FontMetadataFormatterTests
{
    [Theory]
    [InlineData(100, "Thin")]
    [InlineData(300, "Light")]
    [InlineData(400, "Regular")]
    [InlineData(600, "SemiBold")]
    [InlineData(700, "Bold")]
    [InlineData(900, "Black")]
    public void DescribeWeight_ReturnsExpectedLabel(int weight, string expected)
    {
        var result = FontMetadataFormatter.DescribeWeight(weight);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(1, "Condensed")]
    [InlineData(2, "Condensed")]
    [InlineData(5, "Normal")]
    [InlineData(9, "Expanded")]
    public void DescribeStretch_ReturnsExpectedLabel(int openTypeStretchFactor, string expected)
    {
        var result = FontMetadataFormatter.DescribeStretch(openTypeStretchFactor);

        Assert.Equal(expected, result);
    }
}
