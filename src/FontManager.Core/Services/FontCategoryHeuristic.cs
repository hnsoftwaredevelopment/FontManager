using FontManager.Core.Models;

namespace FontManager.Core.Services;

/// <summary>
/// Stelt een hoofdcategorie voor op basis van sleutelwoorden in de familienaam (zie §7.3 van het
/// ontwerp). Bewust alleen keyword-heuristiek: OS/2-PANOSE-tabelvelden zouden een betrouwbaardere
/// indicatie geven, maar WPF biedt daar geen eenvoudige API voor (dat zou losse binaire
/// tabel-parsing vereisen). Dit is dus altijd een *voorstel* — de gebruiker kan het met één klik
/// overschrijven via <see cref="FontClassificationStore"/>, en die keuze wordt daarna nooit meer
/// door een herscan overschreven.
/// </summary>
public static class FontCategoryHeuristic
{
    public static FontCategory Suggest(string familyName)
    {
        if (string.IsNullOrWhiteSpace(familyName))
        {
            return FontCategory.Unclassified;
        }

        // Volgorde is relevant: specifiekere/zeldzamere sleutelwoorden eerst, zodat bv. een font
        // met zowel "Mono" als "Slab" in de naam niet per ongeluk als Slab Serif eindigt.
        if (ContainsAny(familyName, "Mono", "Code", "Console", "Terminal", "Typewriter"))
        {
            return FontCategory.Monospace;
        }

        if (ContainsAny(familyName, "Wingding", "Dingbat", "Icon", "Symbol", "Emoji", "Webdings"))
        {
            return FontCategory.Symbol;
        }

        if (ContainsAny(familyName, "Blackletter", "Fraktur", "Textura", "Old English"))
        {
            return FontCategory.Blackletter;
        }

        if (ContainsAny(familyName, "Script", "Hand", "Brush", "Calligraphy", "Signature", "Cursive"))
        {
            return FontCategory.Script;
        }

        if (ContainsAny(familyName, "Slab"))
        {
            return FontCategory.SlabSerif;
        }

        if (ContainsAny(familyName, "Display", "Deco", "Poster", "Titling"))
        {
            return FontCategory.Display;
        }

        if (ContainsAny(familyName, "Sans"))
        {
            return FontCategory.SansSerif;
        }

        if (ContainsAny(familyName, "Serif"))
        {
            return FontCategory.Serif;
        }

        // Geen betrouwbaar sleutelwoord gevonden: bewust "Ongeclassificeerd" in plaats van
        // giswerk tussen Serif/Sans Serif.
        return FontCategory.Unclassified;
    }

    private static bool ContainsAny(string value, params string[] keywords) =>
        keywords.Any(k => value.Contains(k, StringComparison.OrdinalIgnoreCase));
}
