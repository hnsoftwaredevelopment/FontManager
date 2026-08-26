using System.Windows.Media;
using FontManager.Core.Models;
using FontManager.Core.Services;
using Xunit;

namespace FontManager.Tests;

public class FontLicenseHeuristicTests
{
    [Theory]
    [InlineData("This Font Software is licensed under the SIL Open Font License, Version 1.1.", FontLicenseType.FreeCommercial)]
    [InlineData("Licensed under the Apache License, Version 2.0", FontLicenseType.FreeCommercial)]
    [InlineData("Free for personal use only. Contact us for a commercial license.", FontLicenseType.PersonalUse)]
    [InlineData("This is a trial version of this font.", FontLicenseType.Trial)]
    [InlineData("Evaluation version — not for production use.", FontLicenseType.Trial)]
    [InlineData("By using this font you agree to the End User License Agreement.", FontLicenseType.CommercialPaid)]
    [InlineData("Please purchase a license at example.com before using this font commercially.", FontLicenseType.CommercialPaid)]
    public void Suggest_RecognizesKnownLicenseText(string licenseDescription, FontLicenseType expected)
    {
        var result = FontLicenseHeuristic.Suggest(licenseDescription, copyrightNotice: null, FontEmbeddingRight.Installable);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Suggest_FallsBackToCopyrightNotice_WhenLicenseDescriptionIsEmpty()
    {
        var result = FontLicenseHeuristic.Suggest(
            licenseDescription: null,
            copyrightNotice: "Copyright 2020 Some Foundry. Licensed under the SIL Open Font License.",
            FontEmbeddingRight.Installable);

        Assert.Equal(FontLicenseType.FreeCommercial, result);
    }

    [Fact]
    public void Suggest_FallsBackToRestrictedEmbedding_WhenTextGivesNoClearAnswer()
    {
        var result = FontLicenseHeuristic.Suggest(
            licenseDescription: "All rights reserved.",
            copyrightNotice: "Copyright 2020 Some Foundry.",
            FontEmbeddingRight.RestrictedLicense);

        Assert.Equal(FontLicenseType.CommercialPaid, result);
    }

    [Fact]
    public void Suggest_ReturnsUnknown_WhenNothingIndicatesALicenseType()
    {
        var result = FontLicenseHeuristic.Suggest(
            licenseDescription: null,
            copyrightNotice: "Copyright 2020 Some Foundry.",
            FontEmbeddingRight.Installable);

        Assert.Equal(FontLicenseType.Unknown, result);
    }

    [Fact]
    public void Suggest_HandlesNullAndEmptyInputWithoutThrowing()
    {
        var result = FontLicenseHeuristic.Suggest(null, null, FontEmbeddingRight.Installable);

        Assert.Equal(FontLicenseType.Unknown, result);
    }
}
