using System.Globalization;
using System.IO;
using System.Windows.Media;
using FontManager.Core.Models;

namespace FontManager.Core.Services;

/// <summary>
/// Installeert en verwijdert fonts voor de huidige Windows-gebruiker (geen adminrechten nodig).
/// Systeembrede (machine-wide) installatie/verwijdering vereist adminrechten en volgt in een latere fase.
/// </summary>
public sealed class FontInstallService : IFontInstallService
{
    private const string FontsRegistryKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";

    // GlyphTypeface.FamilyNames is (anders dan FontFamily.FamilyNames/Typeface.FaceNames) een
    // CultureInfo-gekeyde dictionary, geen XmlLanguage-gekeyde — vandaar dit apart gehouden type.
    private static readonly CultureInfo PreferredCulture = CultureInfo.GetCultureInfo("en-US");

    private readonly AppInstalledFontsRegistry _appInstalledRegistry;

    public FontInstallService(AppInstalledFontsRegistry appInstalledRegistry)
    {
        _appInstalledRegistry = appInstalledRegistry;
    }

    public Task<InstalledFontFace> InstallForCurrentUserAsync(string sourceFilePath, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => InstallForCurrentUser(sourceFilePath), cancellationToken);
    }

    public Task RemoveAsync(InstalledFontFace face, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Remove(face), cancellationToken);
    }

    private InstalledFontFace InstallForCurrentUser(string sourceFilePath)
    {
        if (!File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("Fontbestand niet gevonden.", sourceFilePath);
        }

        var extension = Path.GetExtension(sourceFilePath);
        if (!extension.Equals(".ttf", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".otf", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"Bestandstype '{extension}' wordt nog niet ondersteund voor installatie.");
        }

        var targetFolder = GetPerUserFontsFolder();
        Directory.CreateDirectory(targetFolder);

        var fileName = Path.GetFileName(sourceFilePath);
        var targetPath = Path.Combine(targetFolder, fileName);

        if (!string.Equals(sourceFilePath, targetPath, StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceFilePath, targetPath, overwrite: true);
        }

        var (familyName, registryDisplayName) = ReadFontNames(targetPath, extension);

        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(FontsRegistryKey, writable: true);
        key.SetValue(registryDisplayName, targetPath);

        NativeMethods.AddFontResource(targetPath);
        BroadcastFontChange();

        // Registreer expliciet dat de app dit font zelf heeft geïnstalleerd, zodat de
        // "Verwijderen"-knop hierna altijd correct beschikbaar is voor dit font, ongeacht of de
        // registry-naam-heuristiek in FontScanService de scope daarna correct herkent.
        // BELANGRIJK: hier moet de schone familienaam gebruikt worden (zonder "(TrueType)"/
        // "(OpenType)"-achtervoegsel) — dat is namelijk ook de naam die FontScanService via WPF's
        // Fonts.SystemFontFamilies terugkrijgt bij de volgende herscan. Registreren onder de
        // registervriendelijke naam (met achtervoegsel) was de reden dat de match altijd faalde.
        _appInstalledRegistry.RecordInstalled(familyName, targetPath);

        return new InstalledFontFace
        {
            FamilyName = familyName,
            FaceName = "Regular",
            Weight = 400,
            WeightLabel = "Regular",
            IsItalic = false,
            StretchLabel = "Normal",
            FilePath = targetPath,
            FileFormat = extension.TrimStart('.').ToUpperInvariant(),
            Scope = FontInstallScope.PerUser
        };
    }

    private void Remove(InstalledFontFace face)
    {
        if (face.Scope != FontInstallScope.PerUser || string.IsNullOrEmpty(face.FilePath))
        {
            throw new InvalidOperationException(
                "Systeembrede fonts kunnen nog niet via de app worden verwijderd (adminrechten vereist).");
        }

        NativeMethods.RemoveFontResource(face.FilePath);
        BroadcastFontChange();
        _appInstalledRegistry.RecordRemoved(face.FilePath);

        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(FontsRegistryKey, writable: true);
        if (key is not null)
        {
            foreach (var valueName in key.GetValueNames())
            {
                if (key.GetValue(valueName) is string path &&
                    string.Equals(path, face.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    key.DeleteValue(valueName, throwOnMissingValue: false);
                }
            }
        }

        if (File.Exists(face.FilePath))
        {
            File.Delete(face.FilePath);
        }
    }

    private static void BroadcastFontChange()
    {
        NativeMethods.SendMessageTimeout(
            new IntPtr(NativeMethods.HWND_BROADCAST),
            NativeMethods.WM_FONTCHANGE,
            UIntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.SMTO_ABORTIFHUNG,
            1000,
            out _);
    }

    /// <summary>
    /// Leest de schone familienaam (voor gebruik in de UI en de <see cref="AppInstalledFontsRegistry"/>)
    /// én de "registervriendelijke" naam (met " (TrueType)"/" (OpenType)"-achtervoegsel, de conventie
    /// die Windows zelf hanteert voor waarden onder de Fonts-registersleutel) apart van elkaar, zodat
    /// ze niet per ongeluk door elkaar gebruikt worden.
    ///
    /// Zie §12.30: dit las de naam voorheen via WPF's <see cref="GlyphTypeface"/> (de "compatibele"
    /// naamroute, OpenType-naamtabel-ID 1/2). Voor sommige fonts — met name uit de Microsoft
    /// 365-"cloud fonts"-cache (§12.26), zoals de "Abadi"-familie — bleek deze route bij Herbert
    /// stelselmatig te falen (aantoonbaar via de bewaarde <see cref="AppInstalledFontsRegistry"/>:
    /// tientallen fonts stonden geregistreerd onder hun eigen numerieke bestandsnaam, bv. "17656736728",
    /// in plaats van hun echte naam — het teken dat de catch hieronder werd geraakt en op de bestandsnaam
    /// terugviel). Dezelfde bestanden werden door <see cref="OpenTypeFontMetadataReader"/> (die de
    /// naamtabel rechtstreeks uit de bytes leest, zonder WPF's fontcache) wél gewoon correct gelezen —
    /// vandaar dat de installatieroute nu diezelfde, gebleken betrouwbaardere lezer als eerste keuze
    /// gebruikt. <see cref="GlyphTypeface"/> blijft staan als extra terugvaloptie voor het (nu nog
    /// theoretische) geval dat ook de bytegebaseerde lezer een bestand niet aankan.
    /// </summary>
    private static (string FamilyName, string RegistryDisplayName) ReadFontNames(string filePath, string extension)
    {
        var typeLabel = extension.Equals(".otf", StringComparison.OrdinalIgnoreCase) ? "OpenType" : "TrueType";

        if (OpenTypeFontMetadataReader.TryRead(filePath, out var metadata) &&
            !string.IsNullOrWhiteSpace(metadata.FamilyName))
        {
            return (metadata.FamilyName, $"{metadata.FamilyName} ({typeLabel})");
        }

        try
        {
            var glyphTypeface = new GlyphTypeface(new Uri(filePath, UriKind.Absolute));
            var familyName = glyphTypeface.FamilyNames.TryGetValue(PreferredCulture, out var name)
                ? name
                : glyphTypeface.FamilyNames.Values.FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(familyName))
            {
                return (familyName, $"{familyName} ({typeLabel})");
            }
        }
        catch (Exception)
        {
            // Val terug op de bestandsnaam als geen van beide leesroutes iets bruikbaars oplevert.
        }

        var fallbackName = Path.GetFileNameWithoutExtension(filePath);
        return (fallbackName, $"{fallbackName} ({typeLabel})");
    }

    /// <summary>
    /// Publiek en static (zie §12.30) zodat <c>MainViewModel.RebuildFamilies</c> hetzelfde doelpad
    /// kan berekenen als deze service daadwerkelijk gebruikt, zonder de foldernaam-logica te dupliceren.
    /// </summary>
    public static string GetPerUserFontsFolder()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Microsoft", "Windows", "Fonts");
    }
}
