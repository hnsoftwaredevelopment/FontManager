namespace FontManager.Core.Services;

/// <summary>Eén categorie in het (basis-)characteroverzicht: een resx-sleutel voor de weergavenaam en de bijbehorende tekenset.</summary>
public sealed record CharacterCategoryDefinition(string LabelKey, string Characters);

/// <summary>
/// Vaste, curatieve basisset van characters per logische categorie voor het character-overzicht
/// per font (zie §2 punt 5 / §12.7 van Architectuur-en-Ontwerp.md). Bewust geen volledige
/// Unicode-enumeratie van alle glyphs die een fontbestand toevallig bevat — Herbert gaf aan dat
/// hij dat overkill vindt (sommige fonts hebben duizenden tekens, incl. hele alfabetten die
/// niemand gebruikt). In plaats daarvan tonen we per font alleen de tekens uit deze basisset die
/// het font ook daadwerkelijk bevat (bepaald via GlyphTypeface.CharacterToGlyphMap in
/// FontFaceViewModel). Deze basisset is bewust uitbreidbaar: extra tekens/categorieën kunnen hier
/// later eenvoudig worden toegevoegd op verzoek.
/// </summary>
public static class CharacterSetCatalog
{
    public static IReadOnlyList<CharacterCategoryDefinition> Categories { get; } = new List<CharacterCategoryDefinition>
    {
        new("CategoryUppercase", "ABCDEFGHIJKLMNOPQRSTUVWXYZ"),
        new("CategoryLowercase", "abcdefghijklmnopqrstuvwxyz"),
        new("CategoryDigits", "0123456789"),
        new("CategoryPunctuation", "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~"),
        new("CategoryDiacritics", "ÀÁÂÃÄÅÇÈÉÊËÌÍÎÏÑÒÓÔÕÖØÙÚÛÜÝŸàáâãäåçèéêëìíîïñòóôõöøùúûüýÿß"),
        new("CategorySymbols", "€£¥$¢©®™§°±×÷¶•…–—“”‘’«»"),
    };
}
