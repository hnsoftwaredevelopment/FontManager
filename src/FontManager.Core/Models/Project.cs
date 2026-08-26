namespace FontManager.Core.Models;

/// <summary>
/// Een door de gebruiker aangemaakt project waaraan fontfamilies gekoppeld kunnen worden (zie
/// §5/§7.4 van het ontwerp en §12.18: het tweede Fase 2-increment, na tags in §12.16/§12.17).
/// Bewust, net als <see cref="FontTag"/>, op familieniveau gekoppeld. Anders dan een tag draagt
/// een projectkoppeling ook een eigen, vrije set "gebruikscontext"-labels (zie
/// <see cref="ProjectMembership"/> en <see cref="Services.FontProjectStore"/>), bijvoorbeeld
/// "Applicatie Header" of "Gebruikersdocumentatie" — Herbert gebruikt dezelfde fontfamilie soms op
/// meerdere plekken tegelijk binnen hetzelfde project.
/// </summary>
/// <param name="Id">Unieke id in de SQLite-tabel <c>Projects</c>.</param>
/// <param name="Name">Weergavenaam van het project, bv. "FontManager". Uniek, ongeacht hoofd-/kleine letters.</param>
/// <param name="Description">Optionele omschrijving (nog niet vanuit de UI in te vullen).</param>
/// <param name="CreatedUtc">Aanmaakmoment (UTC).</param>
/// <param name="Directory">
/// Optionele projectmap (zie §12.19): een map waarnaar de bestanden van een aan dit project
/// gekoppeld font met één klik gekopieerd kunnen worden (bv. de resources-map van een C#-project).
/// <c>null</c> zolang er nog geen map is ingesteld — de "Kopieer naar projectmap"-knop verschijnt
/// dan niet in de UI.
/// </param>
public sealed record Project(int Id, string Name, string? Description, DateTime CreatedUtc, string? Directory = null);
