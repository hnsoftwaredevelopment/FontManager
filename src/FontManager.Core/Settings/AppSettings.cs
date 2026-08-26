namespace FontManager.Core.Settings;

/// <summary>
/// Applicatie-instellingen die tussen sessies bewaard blijven (taal, thema, gescande mappen).
/// </summary>
public sealed class AppSettings
{
    /// <summary>Cultuurcode van de UI-taal, bv. "nl-NL", "en-US", "de-DE".</summary>
    public string Language { get; set; } = "nl-NL";

    /// <summary>Naam van het actieve kleurthema, bv. "Light", "Dark".</summary>
    public string Theme { get; set; } = "Light";

    /// <summary>
    /// Mappen die op de achtergrond worden gescand op fontbestanden die (nog) niet zijn
    /// geïnstalleerd. Leeg bij eerste gebruik: de app vult dit dan met standaardmappen
    /// (Downloads, Bureaublad) als die bestaan.
    /// </summary>
    public List<string> WatchedDirectories { get; set; } = new();

    /// <summary>
    /// Of de Projecten-functie (linkerpaneel-filter en detailpaneel, zie §12.18) zichtbaar is —
    /// standaard aan. Herbert gaf al bij het bouwen van Projecten aan dat dit voor een "normale"
    /// gebruiker overkill kan zijn en wilde dit later via een instellingenscherm kunnen
    /// uit-/aanzetten (zie §12.23).
    /// </summary>
    public bool ProjectsFeatureEnabled { get; set; } = true;
}
