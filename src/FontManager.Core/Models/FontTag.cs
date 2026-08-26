namespace FontManager.Core.Models;

/// <summary>
/// Een door de gebruiker aangemaakt label dat aan fontfamilies gekoppeld kan worden (zie §5/§7.4
/// van het ontwerp en §12.16: het eerste Fase 2-increment na categorisatie/licentietype). Bewust
/// op familieniveau gekoppeld (niet per losse face) — net als <see cref="Services.FontClassificationStore"/>
/// sluit dat aan bij hoe de rest van de app al werkt: de fontlijst en het detailpaneel draaien om
/// de familie, niet om de individuele stijl.
/// </summary>
/// <param name="Id">Unieke id in de SQLite-tabel <c>Tags</c>.</param>
/// <param name="Name">Weergavenaam van de tag, bv. "Huisstijl" of "Klant X". Uniek, ongeacht hoofd-/kleine letters.</param>
/// <param name="ColorHex">Optionele hexkleur (bv. "#4F8EF7") voor de tag-chip; <c>null</c> = standaardkleur.</param>
public sealed record FontTag(int Id, string Name, string? ColorHex);
