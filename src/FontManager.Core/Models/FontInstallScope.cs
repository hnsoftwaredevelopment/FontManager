namespace FontManager.Core.Models;

/// <summary>
/// Geeft aan in welke installatie-scope een fontbestand actief is.
/// </summary>
public enum FontInstallScope
{
    /// <summary>Onbekend / kon niet worden vastgesteld (maar wel als geïnstalleerd gezien).</summary>
    Unknown,

    /// <summary>Alleen geïnstalleerd voor de huidige Windows-gebruiker (geen adminrechten nodig).</summary>
    PerUser,

    /// <summary>Systeembreed geïnstalleerd voor alle gebruikers (adminrechten nodig om te wijzigen).</summary>
    Machine,

    /// <summary>Gevonden op schijf (bv. via een gescande map), maar (nog) niet geïnstalleerd.</summary>
    NotInstalled
}
