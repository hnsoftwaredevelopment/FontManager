using FontManager.Core.Models;

namespace FontManager.App.ViewModels;

/// <summary>Koppelt elke <see cref="FontCategory"/>-waarde aan de resx-sleutel voor de vertaalde weergavenaam.</summary>
public static class FontCategoryDisplay
{
    public static string LabelKeyFor(FontCategory category) => category switch
    {
        FontCategory.Serif => "FontCategorySerif",
        FontCategory.SansSerif => "FontCategorySansSerif",
        FontCategory.Script => "FontCategoryScript",
        FontCategory.Display => "FontCategoryDisplay",
        FontCategory.SlabSerif => "FontCategorySlabSerif",
        FontCategory.Monospace => "FontCategoryMonospace",
        FontCategory.Blackletter => "FontCategoryBlackletter",
        FontCategory.Symbol => "FontCategorySymbol",
        _ => "FontCategoryUnclassified"
    };

    public static string LabelKeyFor(FontLicenseType licenseType) => licenseType switch
    {
        FontLicenseType.FreeCommercial => "LicenseTypeFreeCommercial",
        FontLicenseType.PersonalUse => "LicenseTypePersonalUse",
        FontLicenseType.Trial => "LicenseTypeTrial",
        FontLicenseType.CommercialPaid => "LicenseTypeCommercialPaid",
        _ => "LicenseTypeUnknown"
    };
}
