namespace FontManager.Core.Models;

/// <summary>
/// Eén concrete variant (gewicht/stijl/breedte) van een fontfamilie. Ondanks de naam
/// representeert deze klasse zowel echt geïnstalleerde faces (Scope = PerUser/Machine/Unknown)
/// als op schijf gevonden maar nog niet geïnstalleerde faces (Scope = NotInstalled) — zie
/// <see cref="Services.FontDriveIndexService"/> voor die laatste categorie.
/// </summary>
public sealed class InstalledFontFace
{
    /// <summary>Naam van de familie waartoe deze face behoort, bv. "Segoe UI".</summary>
    public required string FamilyName { get; init; }

    /// <summary>Weergavenaam van deze specifieke face, bv. "Bold Italic".</summary>
    public required string FaceName { get; init; }

    /// <summary>Numeriek gewicht, 1-999 (Thin=100 .. Black=900, Regular=400).</summary>
    public int Weight { get; init; }

    /// <summary>Menselijk leesbaar gewichtslabel, bv. "Bold".</summary>
    public required string WeightLabel { get; init; }

    /// <summary>True als dit een cursieve/schuine variant is.</summary>
    public bool IsItalic { get; init; }

    /// <summary>Rekbreedte van de face, bv. "Condensed", "Normal", "Expanded".</summary>
    public required string StretchLabel { get; init; }

    /// <summary>Volledig bestandspad, indien bekend.</summary>
    public string? FilePath { get; init; }

    /// <summary>Bestandsformaat, bv. "TTF", "OTF".</summary>
    public string? FileFormat { get; init; }

    /// <summary>Installatie-scope: per-gebruiker, machine-breed, onbekend, of niet-geïnstalleerd.</summary>
    public FontInstallScope Scope { get; init; } = FontInstallScope.Unknown;

    /// <summary>True als dit font daadwerkelijk geïnstalleerd is (ongeacht scope).</summary>
    public bool IsInstalled => Scope != FontInstallScope.NotInstalled;

    /// <summary>
    /// True als dit font veilig zonder adminrechten kan worden verwijderd
    /// (per-gebruiker geïnstalleerd vanuit de lokale gebruikersmap).
    /// </summary>
    public bool CanRemoveWithoutElevation => Scope == FontInstallScope.PerUser && !string.IsNullOrEmpty(FilePath);
}
