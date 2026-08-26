using System.IO;

namespace FontManager.Core.Services;

/// <summary>Bestandsgegevens verzameld tijdens één scan-pass van een map.</summary>
public readonly record struct DirectoryFontScanResult(IReadOnlyList<string> FontFiles, IReadOnlyList<string> SubDirectories);

/// <summary>
/// Bestandssysteemhulp om fontbestanden (.ttf/.otf/.ttc/.otc) te vinden. Alle members zijn
/// defensief: mappen die niet gelezen kunnen worden, worden overgeslagen in plaats van een
/// exception te gooien — een volledige schijf bevat altijd wel een paar beveiligde locaties.
/// Rechtstreeks naar het scanpatroon van DirectoryScanner.cs in de SVGViewer-app.
/// </summary>
public static class FontFileScanner
{
    public static readonly string[] FontExtensions = { ".ttf", ".otf", ".ttc", ".otc" };

    /// <summary>
    /// Mapnamen die nooit de moeite waard zijn om te scannen. "Windows" wordt hier bewust
    /// overgeslagen: alle daar geïnstalleerde systeemfonts komen al binnen via de
    /// registry-scan in <see cref="FontScanService"/> — die boom nog eens doorzoeken zou
    /// alleen tijd kosten zonder nieuwe informatie op te leveren.
    /// </summary>
    private static readonly string[] SkippedFolderNames =
    {
        "$Recycle.Bin",
        "System Volume Information",
        "$WinREAgent",
        "Config.Msi",
        "Windows",
        "WindowsApps"
    };

    public static string NormalizeFolderPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var trimmed = path.TrimEnd('\\', '/');

        if (trimmed.Length == 2 && trimmed[1] == ':' && char.IsLetter(trimmed[0]))
        {
            return trimmed + "\\";
        }

        return trimmed.Length == 0 ? path : trimmed;
    }

    /// <summary>
    /// Scant één map in een enkele, ongesorteerde pass (voor de achtergrondscan).
    /// </summary>
    public static DirectoryFontScanResult ScanDirectory(string path, CancellationToken cancellationToken = default)
    {
        var fontFiles = new List<string>();
        var subDirectories = new List<string>();

        try
        {
            foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (entry is DirectoryInfo directory)
                {
                    if (IsScannable(directory))
                    {
                        subDirectories.Add(NormalizeFolderPath(directory.FullName));
                    }
                }
                else if (entry is FileInfo file && IsFontFile(file.Name))
                {
                    fontFiles.Add(file.FullName);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            // De toegankelijke entries die al gevonden zijn blijven nuttig; de rest van de map
            // wordt behandeld als onleesbaar, net als in de legacy-aanpak van SVGViewer.
        }

        return new DirectoryFontScanResult(fontFiles, subDirectories);
    }

    private static bool IsFontFile(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return FontExtensions.Any(ext => ext.Equals(extension, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsScannable(DirectoryInfo directory)
    {
        try
        {
            // Bewust NIET elke map met FileAttributes.ReparsePoint overslaan: cloudopslag-
            // providers zoals OneDrive/SharePoint (Files On-Demand) markeren OOK gewone,
            // gesynchroniseerde mappen met deze vlag (bv. via "OneDrive Known Folder Move"
            // verplaatste Documenten/Downloads-mappen) — dat zijn geen symlinks/junctions en
            // moeten wél gescand worden. LinkTarget (sinds .NET 6) lost specifiek symbolische
            // links én junctions/mount points op (en alléén die), en is null voor overige
            // reparse-tags zoals cloudplaceholders — dat is precies waar we hier tegen willen
            // beschermen: een échte map-lus (symlink/junction die naar zichzelf of een
            // voorouder terugwijst) mag niet oneindig doorzocht worden.
            if (directory.LinkTarget is not null)
            {
                return false;
            }

            if (directory.Attributes.HasFlag(FileAttributes.System))
            {
                return false;
            }

            return !SkippedFolderNames.Contains(directory.Name, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
