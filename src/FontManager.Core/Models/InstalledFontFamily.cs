namespace FontManager.Core.Models;

/// <summary>
/// Groepeert alle gevonden faces van dezelfde fontfamilie. Een familie kan een mix zijn van
/// geïnstalleerde en (nog) niet-geïnstalleerde faces, bv. wanneer je "Roboto Regular" al hebt
/// geïnstalleerd maar "Roboto Black" alleen nog in een gescande map staat.
/// </summary>
public sealed class InstalledFontFamily
{
    public required string FamilyName { get; init; }

    public required IReadOnlyList<InstalledFontFace> Faces { get; init; }

    /// <summary>True als minstens één face van deze familie daadwerkelijk geïnstalleerd is.</summary>
    public bool IsInstalled { get; init; } = true;
}
