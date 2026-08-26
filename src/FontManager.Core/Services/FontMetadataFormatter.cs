namespace FontManager.Core.Services;

/// <summary>
/// Zet ruwe font-metadata (numeriek gewicht, rekfactor) om naar leesbare labels.
/// Bewust los van <see cref="FontScanService"/> gehouden zodat deze mapping zonder
/// een echte Windows-fontcollectie unit-testbaar is.
/// </summary>
public static class FontMetadataFormatter
{
    /// <summary>Zet een numeriek OpenType-gewicht (100-900) om naar een leesbaar label.</summary>
    public static string DescribeWeight(int weight) => weight switch
    {
        <= 149 => "Thin",
        <= 249 => "Extra Light",
        <= 349 => "Light",
        <= 449 => "Regular",
        <= 549 => "Medium",
        <= 649 => "SemiBold",
        <= 749 => "Bold",
        <= 849 => "Extra Bold",
        _ => "Black"
    };

    /// <summary>Zet een numerieke OpenType-rekfactor (1-9) om naar een leesbaar breedtelabel.</summary>
    public static string DescribeStretch(int openTypeStretchFactor) => openTypeStretchFactor switch
    {
        <= 2 => "Condensed",
        <= 5 => "Normal",
        _ => "Expanded"
    };
}
