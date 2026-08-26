namespace FontManager.Core.Services;

/// <summary>Rauwe typografische metadata zoals rechtstreeks uit een fontbestand gelezen.</summary>
public readonly record struct FontFileMetadata(
    string FamilyName,
    string FaceName,
    int Weight,
    string WeightLabel,
    bool IsItalic,
    string StretchLabel,
    string FileFormat);

/// <summary>
/// Leest typografische metadata (familienaam, face-naam, gewicht, stijl, breedte) rechtstreeks
/// uit een fontbestand op schijf. Gebruikt tijdens het scannen van mappen naar (nog) niet-
/// geïnstalleerde fonts, én tijdens het matchen van geregistreerde fontbestanden aan
/// geïnstalleerde fonts in <see cref="FontScanService"/>.
///
/// Delegeert sinds 2026-08-18 naar <see cref="OpenTypeFontMetadataReader"/>, die de OpenType-
/// tabellen rechtstreeks uit de bestandsbytes parseert in plaats van via WPF's
/// Fonts.GetFontFamilies(Uri) — die laatste route loopt via de gedeelde
/// "PresentationFontCache"-achtergrondservice van Windows, die bij het snel achter elkaar
/// inlezen van veel losse fontbestanden (zoals bij een mapscan) metadata van het ene bestand aan
/// een ANDER bestandspad bleek te kunnen koppelen — zie het bijbehorende bugrapport in §12.13-
/// vervolg van de architectuurdocumentatie. Deze klasse blijft als dun, stabiel aanroeppunt
/// bestaan zodat callers niet hoeven te weten welke leesroute daaronder wordt gebruikt.
/// </summary>
public static class FontFileMetadataReader
{
    public static bool TryRead(string filePath, out FontFileMetadata metadata) =>
        OpenTypeFontMetadataReader.TryRead(filePath, out metadata);
}
