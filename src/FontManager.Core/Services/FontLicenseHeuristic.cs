using System.Windows.Media;
using FontManager.Core.Models;

namespace FontManager.Core.Services;

/// <summary>
/// Stelt een licentietype voor op basis van informatie die rechtstreeks uit het fontbestand zelf
/// gelezen kan worden (zie §12.12 van het ontwerp): de licentie-omschrijving (OpenType
/// naam-tabel-ID 13, via <see cref="GlyphTypeface.LicenseDescriptions"/>), het copyright-veld
/// (naam-tabel-ID 0, via <see cref="GlyphTypeface.Copyrights"/>) en de embedding-rechten uit de
/// OS/2-tabel (<see cref="GlyphTypeface.EmbeddingRights"/>).
/// </summary>
/// <remarks>
/// Net als <see cref="FontCategoryHeuristic"/> is dit altijd een *voorstel*: fontmakers vullen
/// deze velden lang niet altijd (correct) in, dus deze heuristiek kan geen garanties geven. De
/// gebruiker kan het voorstel met één klik overschrijven, en die keuze wordt daarna nooit meer
/// door een herscan overschreven — zie <see cref="FontClassificationStore"/>.
/// </remarks>
public static class FontLicenseHeuristic
{
    public static FontLicenseType Suggest(string? licenseDescription, string? copyrightNotice, FontEmbeddingRight embeddingRight)
    {
        var text = $"{licenseDescription} {copyrightNotice}".ToLowerInvariant();

        // Volgorde is relevant: meest specifieke/betrouwbare aanwijzingen eerst.
        if (ContainsAny(text, "open font license", "sil ofl", "apache license"))
        {
            return FontLicenseType.FreeCommercial;
        }

        if (ContainsAny(text, "personal use only", "personal use license", "non-commercial use", "not for commercial use"))
        {
            return FontLicenseType.PersonalUse;
        }

        if (ContainsAny(text, "trial version", "trial use", "demo version", "evaluation only", "evaluation version"))
        {
            return FontLicenseType.Trial;
        }

        if (ContainsAny(text, "end user license agreement", "eula", "license agreement", "may not be redistributed",
                "single user license", "desktop license", "please purchase", "purchase a license", "licensed, not sold"))
        {
            return FontLicenseType.CommercialPaid;
        }

        // Fallback op de embedding-rechten uit de OS/2-tabel: "RestrictedLicense" betekent dat het
        // font niet zonder toestemming van de eigenaar mag worden ingebed/uitgewisseld — geen
        // waterdicht bewijs van een betaald bureaulicentiemodel (fsType regelt strikt genomen
        // alleen document-embedding, niet desktopgebruik), maar in de praktijk een bruikbare
        // aanwijzing wanneer de tekstvelden hierboven niets duidelijks opleverden.
        if (embeddingRight == FontEmbeddingRight.RestrictedLicense)
        {
            return FontLicenseType.CommercialPaid;
        }

        return FontLicenseType.Unknown;
    }

    private static bool ContainsAny(string haystack, params string[] needles) =>
        needles.Any(n => haystack.Contains(n, StringComparison.Ordinal));
}
