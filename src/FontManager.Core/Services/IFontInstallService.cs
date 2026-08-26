using FontManager.Core.Models;

namespace FontManager.Core.Services;

/// <summary>
/// Installeert en verwijdert fonts voor de huidige gebruiker (geen adminrechten nodig).
/// Systeembrede (machine-wide) installatie/verwijdering volgt in een latere fase.
/// </summary>
public interface IFontInstallService
{
    /// <summary>
    /// Installeert het fontbestand op <paramref name="sourceFilePath"/> voor de huidige gebruiker.
    /// </summary>
    Task<InstalledFontFace> InstallForCurrentUserAsync(string sourceFilePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Verwijdert een eerder per-gebruiker geïnstalleerd font. Gooit een <see cref="InvalidOperationException"/>
    /// als het font systeembreed is geïnstalleerd (adminrechten vereist, nog niet ondersteund).
    /// </summary>
    Task RemoveAsync(InstalledFontFace face, CancellationToken cancellationToken = default);
}
