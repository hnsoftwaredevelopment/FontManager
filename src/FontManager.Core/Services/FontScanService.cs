using System.Windows;
using System.Windows.Media;
using FontManager.Core.Models;
using Microsoft.Win32;

namespace FontManager.Core.Services;

/// <summary>
/// Detecteert de op dit systeem geïnstalleerde fonts via de WPF-fontcollectie (System.Windows.Media.Fonts),
/// aangevuld met de Windows-registry om bestandslocatie en installatie-scope (gebruiker/systeem) te bepalen.
/// </summary>
public sealed class FontScanService : IFontScanService
{
    private const string FontsRegistrySubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";

    private readonly AppInstalledFontsRegistry _appInstalledRegistry;

    public FontScanService(AppInstalledFontsRegistry appInstalledRegistry)
    {
        _appInstalledRegistry = appInstalledRegistry;
    }

    public Task<IReadOnlyList<InstalledFontFamily>> ScanInstalledFontsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ScanInstalledFonts(_appInstalledRegistry, cancellationToken), cancellationToken);
    }

    private static IReadOnlyList<InstalledFontFamily> ScanInstalledFonts(
        AppInstalledFontsRegistry appInstalledRegistry,
        CancellationToken cancellationToken)
    {
        var machineFontFiles = ReadFontRegistryFiles(
            Registry.LocalMachine,
            Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            FontInstallScope.Machine);

        var userFontFiles = ReadFontRegistryFiles(
            Registry.CurrentUser,
            GetPerUserFontsFolder(),
            FontInstallScope.PerUser);

        // Deze index is nu alleen nog een FALLBACK (zie ResolveFileAndScope) voor het zeldzame geval
        // dat WPF zelf geen bestands-URI voor een typeface teruggeeft — zie §12.6 in de architectuur-
        // documentatie voor waarom naam-matching alléén niet robuust genoeg bleek.
        var userIndex = BuildFontFileIndex(userFontFiles);
        var machineIndex = BuildFontFileIndex(machineFontFiles);

        var perUserFontsFolder = GetPerUserFontsFolder();
        var machineFontsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        var families = new List<InstalledFontFamily>();

        foreach (var fontFamily in Fonts.SystemFontFamilies)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var familyName = WpfFontNameResolver.GetPreferredFamilyName(fontFamily);
            var faces = new List<InstalledFontFace>();

            foreach (var typeface in fontFamily.GetTypefaces())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!typeface.TryGetGlyphTypeface(out var glyphTypeface))
                {
                    continue;
                }

                var faceName = WpfFontNameResolver.GetPreferredFaceName(typeface);
                var weight = typeface.Weight.ToOpenTypeWeight();
                var isItalic = typeface.Style == FontStyles.Italic || typeface.Style == FontStyles.Oblique;
                var stretchLabel = FontMetadataFormatter.DescribeStretch(typeface.Stretch.ToOpenTypeStretch());

                var (filePath, scope) = ResolveFileAndScope(
                    glyphTypeface, familyName, faceName, perUserFontsFolder, machineFontsFolder, userIndex, machineIndex);

                // Voor fonts die de app zelf heeft geïnstalleerd willen we dat met zekerheid weten,
                // zodat "Verwijderen" altijd beschikbaar is voor zo'n font — vandaar deze expliciete
                // override, onafhankelijk van de registry/bestand-matching hierboven.
                if (appInstalledRegistry.IsAppInstalled(familyName, filePath))
                {
                    scope = FontInstallScope.PerUser;
                    filePath ??= appInstalledRegistry.TryGetFilePath(familyName);
                }

                faces.Add(new InstalledFontFace
                {
                    FamilyName = familyName,
                    FaceName = faceName,
                    Weight = weight,
                    WeightLabel = FontMetadataFormatter.DescribeWeight(weight),
                    IsItalic = isItalic,
                    StretchLabel = stretchLabel,
                    FilePath = filePath,
                    FileFormat = filePath is null ? null : System.IO.Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant(),
                    Scope = scope
                });
            }

            if (faces.Count == 0)
            {
                continue;
            }

            families.Add(new InstalledFontFamily
            {
                FamilyName = familyName,
                Faces = faces,
                IsInstalled = true
            });
        }

        return families
            .OrderBy(f => f.FamilyName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Bepaalt bestandspad en installatie-scope voor een typeface. Primaire route: WPF geeft voor
    /// een geïnstalleerd font zelf al de exacte bestandslocatie terug via
    /// <see cref="GlyphTypeface.FontUri"/> — dat is de daadwerkelijke bron van waarheid, dus is
    /// hiervoor geen enkele naam-matching-heuristiek meer nodig. Dat is bewust: naam-matching (ook
    /// via de daadwerkelijke bestandsinhoud, zie §12.4/§12.5) bleek keer op keer nieuwe fonts te
    /// missen omdat losse/handgemaakte fonts onderling inconsistente naam-tabellen hebben — soms
    /// zelfs tussen bestanden binnen dezelfde "familie" (bijv. "11S01 Tuesday" vs. "11S01 Tuesday
    /// Offset"). De naam-index blijft alleen nog als fallback bestaan voor het zeldzame geval dat
    /// <see cref="GlyphTypeface.FontUri"/> onverwacht niet oplosbaar is.
    /// </summary>
    private static (string? filePath, FontInstallScope scope) ResolveFileAndScope(
        GlyphTypeface glyphTypeface,
        string familyName,
        string faceName,
        string perUserFontsFolder,
        string machineFontsFolder,
        IReadOnlyDictionary<string, (string FilePath, FontInstallScope Scope)> userIndex,
        IReadOnlyDictionary<string, (string FilePath, FontInstallScope Scope)> machineIndex)
    {
        var directPath = TryGetFilePath(glyphTypeface);
        if (directPath is not null)
        {
            return (directPath, DetermineScope(directPath, perUserFontsFolder, machineFontsFolder));
        }

        // Fallback: de naam-gebaseerde matching via de registry.
        var faceKey = $"{familyName}|{faceName}";

        if (userIndex.TryGetValue(faceKey, out var userFace))
        {
            return (userFace.FilePath, userFace.Scope);
        }

        if (machineIndex.TryGetValue(faceKey, out var machineFace))
        {
            return (machineFace.FilePath, machineFace.Scope);
        }

        // Fallback op familienaam alleen: vangt fonts met maar één face op, of gevallen waarin de
        // face-naam die WPF rapporteert net iets anders is geformuleerd dan wat er in het bestand staat.
        if (userIndex.TryGetValue(familyName, out var userFamily))
        {
            return (userFamily.FilePath, userFamily.Scope);
        }

        if (machineIndex.TryGetValue(familyName, out var machineFamily))
        {
            return (machineFamily.FilePath, machineFamily.Scope);
        }

        return (null, FontInstallScope.Unknown);
    }

    private static string? TryGetFilePath(GlyphTypeface glyphTypeface)
    {
        try
        {
            var uri = glyphTypeface.FontUri;
            if (uri is { IsAbsoluteUri: true, IsFile: true })
            {
                return uri.LocalPath;
            }
        }
        catch
        {
            // Zeldzaam: sommige glyphtypefaces leveren geen oplosbare bestands-URI op.
        }

        return null;
    }

    private static FontInstallScope DetermineScope(string filePath, string perUserFontsFolder, string machineFontsFolder)
    {
        if (IsWithinFolder(filePath, perUserFontsFolder))
        {
            return FontInstallScope.PerUser;
        }

        if (IsWithinFolder(filePath, machineFontsFolder))
        {
            return FontInstallScope.Machine;
        }

        return FontInstallScope.Unknown;
    }

    private static bool IsWithinFolder(string filePath, string folder)
    {
        var fullFolder = System.IO.Path.GetFullPath(folder).TrimEnd(System.IO.Path.DirectorySeparatorChar)
            + System.IO.Path.DirectorySeparatorChar;
        var fullFile = System.IO.Path.GetFullPath(filePath);
        return fullFile.StartsWith(fullFolder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Leest voor elk geregistreerd fontbestand de écht ingelezen familie-/face-naam (via
    /// <see cref="FontFileMetadataReader"/>), zodat matching tegen WPF's fontcollectie gebeurt op
    /// de naam die WPF zelf voor dat bestand rapporteert — in plaats van op de soms afwijkende
    /// registerwaarde-tekst.
    /// </summary>
    private static Dictionary<string, (string FilePath, FontInstallScope Scope)> BuildFontFileIndex(
        IReadOnlyList<(string FilePath, FontInstallScope Scope)> registeredFiles)
    {
        var index = new Dictionary<string, (string FilePath, FontInstallScope Scope)>(StringComparer.OrdinalIgnoreCase);

        foreach (var (filePath, scope) in registeredFiles)
        {
            if (!System.IO.File.Exists(filePath))
            {
                continue;
            }

            if (!FontFileMetadataReader.TryRead(filePath, out var metadata))
            {
                continue;
            }

            index.TryAdd($"{metadata.FamilyName}|{metadata.FaceName}", (filePath, scope));
            index.TryAdd(metadata.FamilyName, (filePath, scope));
        }

        return index;
    }

    private static List<(string FilePath, FontInstallScope Scope)> ReadFontRegistryFiles(
        RegistryKey root, string baseFolder, FontInstallScope scope)
    {
        var result = new List<(string FilePath, FontInstallScope Scope)>();

        using var key = root.OpenSubKey(FontsRegistrySubKey);
        if (key is null)
        {
            return result;
        }

        foreach (var valueName in key.GetValueNames())
        {
            if (key.GetValue(valueName) is not string fileValue || string.IsNullOrWhiteSpace(fileValue))
            {
                continue;
            }

            var fullPath = System.IO.Path.IsPathRooted(fileValue)
                ? fileValue
                : System.IO.Path.Combine(baseFolder, fileValue);

            result.Add((fullPath, scope));
        }

        return result;
    }

    private static string GetPerUserFontsFolder()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return System.IO.Path.Combine(localAppData, "Microsoft", "Windows", "Fonts");
    }
}
