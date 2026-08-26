using FontManager.Core.Models;

namespace FontManager.Core.Services;

/// <summary>
/// Detecteert de op dit systeem geïnstalleerde fonts.
/// </summary>
public interface IFontScanService
{
    /// <summary>
    /// Scant alle systeem- en gebruikersfonts en groepeert ze per familie.
    /// </summary>
    Task<IReadOnlyList<InstalledFontFamily>> ScanInstalledFontsAsync(CancellationToken cancellationToken = default);
}
