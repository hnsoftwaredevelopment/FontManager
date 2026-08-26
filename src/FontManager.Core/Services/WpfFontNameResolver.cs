using System.Windows.Markup;
using System.Windows.Media;

namespace FontManager.Core.Services;

/// <summary>
/// Bepaalt op één centrale plek welke familie-/face-naam uit WPF's <see cref="FontFamily"/>/
/// <see cref="Typeface"/>-objecten wordt gebruikt voor weergave én matching.
///
/// Belangrijk: dit is bewust dezelfde naamgevingsroute die <see cref="Fonts.SystemFontFamilies"/>
/// gebruikt (de "typografische"/preferred-naam, OpenType name-ID 16/17 wanneer aanwezig). Dat is
/// een ANDER naamgevingsschema dan wat <see cref="GlyphTypeface"/> rechtstreeks rapporteert (de
/// "compatibele" naam, name-ID 1/2). Voor de meeste fonts zijn beide gelijk, maar bij sommige —
/// vaak gratis/handgemaakte — fonts wijken ze af (bijv. "11S01 Black Tuesday"/"Regular" via
/// GlyphTypeface vs. "11S01 Tuesday"/"Black" via FontFamily/Typeface). Als de ene kant van een
/// matching-vergelijking via GlyphTypeface leest en de andere kant via FontFamily/Typeface, matcht
/// zo'n font nooit — en dat was precies de oorzaak van een bug waarbij het bestandspad van
/// specifieke fonts niet gevonden kon worden. Door zowel <see cref="FontScanService"/> als
/// <see cref="FontFileMetadataReader"/> deze resolver te laten gebruiken, lezen ze altijd
/// consistent dezelfde naam.
/// </summary>
internal static class WpfFontNameResolver
{
    private static readonly XmlLanguage PreferredLanguage = XmlLanguage.GetLanguage("en-us");

    public static string GetPreferredFamilyName(FontFamily family)
    {
        if (family.FamilyNames.TryGetValue(PreferredLanguage, out var name))
        {
            return name;
        }

        return family.FamilyNames.Values.FirstOrDefault() ?? family.Source;
    }

    public static string GetPreferredFaceName(Typeface typeface)
    {
        if (typeface.FaceNames.TryGetValue(PreferredLanguage, out var name))
        {
            return name;
        }

        return typeface.FaceNames.Values.FirstOrDefault() ?? "Regular";
    }
}
