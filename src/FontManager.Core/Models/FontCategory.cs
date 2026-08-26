namespace FontManager.Core.Models;

/// <summary>
/// Vaste hoofdcategorieën uit de visuele classificatietaxonomie (zie §6 van het ontwerp).
/// <see cref="Unclassified"/> is bewust toegevoegd naast de acht ontwerp-categorieën: als de
/// heuristiek (zie <see cref="Services.FontCategoryHeuristic"/>) geen betrouwbaar sleutelwoord
/// vindt in de familienaam, is een eerlijke "nog niet bepaald" beter dan giswerk tussen
/// bijvoorbeeld Serif en Sans Serif — dat zou zonder glyph-analyse te vaak fout zijn.
/// </summary>
public enum FontCategory
{
    Unclassified,
    Serif,
    SansSerif,
    Script,
    Display,
    SlabSerif,
    Monospace,
    Blackletter,
    Symbol
}
