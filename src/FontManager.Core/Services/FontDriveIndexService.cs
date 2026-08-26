using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace FontManager.Core.Services;

/// <summary>
/// Voortgangsinformatie die tijdens een achtergrond-schijfscan wordt gerapporteerd.
/// Volgt hetzelfde patroon als SVGViewer's ScanProgress: lichte, veelvuldig
/// gerapporteerde snapshot zodat de UI een levendige statusregel kan tonen
/// zonder de scan zelf te vertragen.
/// </summary>
/// <param name="RootPath">De hoofdmap waarvoor de scan wordt uitgevoerd.</param>
/// <param name="FoldersScanned">Aantal mappen dat tot nu toe is doorzocht.</param>
/// <param name="FontFilesFound">Aantal fontbestanden dat tot nu toe is gevonden.</param>
/// <param name="CurrentPath">De map die momenteel wordt gescand (voor weergave).</param>
public readonly record struct FontDriveScanProgress(
    string RootPath,
    int FoldersScanned,
    int FontFilesFound,
    string CurrentPath);

/// <summary>
/// Resultaat van een (mogelijk deels afgebroken) schijfscan naar fontbestanden.
/// De <see cref="Files"/>-index is een ConcurrentDictionary zodat de UI-thread
/// veilig kan lezen terwijl de achtergrondscan nog loopt (progressive updates),
/// net zoals SvgIndexService dat doet voor SVG-bestanden.
/// </summary>
public sealed class DiscoveredFontIndex
{
    /// <summary>Alle gevonden fontbestanden, key = volledig, genormaliseerd bestandspad.</summary>
    public ConcurrentDictionary<string, FontFileMetadata> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Totaal aantal mappen dat is doorzocht tijdens deze scan.</summary>
    public int TotalFoldersScanned { get; set; }

    /// <summary>True als de scan is afgebroken (annulering) voordat hij volledig klaar was.</summary>
    public bool WasCancelled { get; set; }

    /// <summary>De genormaliseerde hoofdmap waarvoor deze index is opgebouwd.</summary>
    public string RootPath { get; set; } = string.Empty;
}

/// <summary>
/// Bewaart de voortgang van een (mogelijk hervatbare) mapscan: welke mappen nog
/// bezocht moeten worden en welke al bezocht zijn. Mirror van SVGViewer's
/// DirectoryScanWorkState: een Stack in plaats van recursie voorkomt stack-overflow
/// bij zeer diepe mapstructuren, en de HashSet voorkomt dat symlink-lussen of
/// dubbel-bereikbare mappen twee keer worden verwerkt.
/// </summary>
public sealed class FontScanWorkState
{
    public Stack<string> Pending { get; } = new();
    public HashSet<string> Visited { get; } = new(StringComparer.OrdinalIgnoreCase);

    public FontScanWorkState(string rootPath)
    {
        Pending.Push(rootPath);
    }
}

/// <summary>
/// Scant een mapstructuur op de achtergrond naar font-bestanden (.ttf/.otf/.ttc/.otc)
/// en leest hun metadata direct uit het bestand, zodat ook niet-geïnstalleerde
/// fonts in de app getoond en vanuit daar geïnstalleerd kunnen worden.
///
/// Dit is bewust opgezet naar het patroon van SVGViewer's DirectoryScanner /
/// SvgIndexService: iteratieve (niet-recursieve) traversal via een Stack,
/// defensieve try/catch per map (onleesbare mappen worden overgeslagen, de scan
/// stopt niet), voortgangsrapportage via IProgress&lt;T&gt;, en ondersteuning voor
/// annulering via CancellationToken.
/// </summary>
public sealed class FontDriveIndexService
{
    private const int ProgressReportIntervalFolders = 25;

    /// <summary>
    /// Bouwt (of vult verder aan) een index van fontbestanden onder <paramref name="rootPath"/>.
    /// Draait op een achtergrond-thread via Task.Run zodat de UI-thread niet blokkeert.
    /// </summary>
    public Task<DiscoveredFontIndex> BuildIndexAsync(
        string rootPath,
        IProgress<FontDriveScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => BuildIndexCore(rootPath, progress, cancellationToken), cancellationToken);
    }

    private static DiscoveredFontIndex BuildIndexCore(
        string rootPath,
        IProgress<FontDriveScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var normalizedRoot = FontFileScanner.NormalizeFolderPath(rootPath);
        var index = new DiscoveredFontIndex { RootPath = normalizedRoot };

        if (string.IsNullOrWhiteSpace(normalizedRoot) || !Directory.Exists(normalizedRoot))
        {
            return index;
        }

        var state = new FontScanWorkState(normalizedRoot);
        var foldersScanned = 0;
        var lastReportedFolder = string.Empty;

        while (state.Pending.Count > 0)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                index.WasCancelled = true;
                break;
            }

            var currentPath = state.Pending.Pop();

            if (!state.Visited.Add(currentPath))
            {
                // Al bezocht (kan gebeuren bij symlinks/junctions die naar elkaar wijzen).
                continue;
            }

            try
            {
                var directoryInfo = new DirectoryInfo(currentPath);
                if (!FontFileScanner.IsScannable(directoryInfo))
                {
                    continue;
                }

                var result = FontFileScanner.ScanDirectory(currentPath, cancellationToken);

                foreach (var fontFile in result.FontFiles)
                {
                    if (FontFileMetadataReader.TryRead(fontFile, out var metadata))
                    {
                        index.Files[fontFile] = metadata;
                    }
                }

                foreach (var subDirectory in result.SubDirectories)
                {
                    state.Pending.Push(subDirectory);
                }
            }
            catch (Exception)
            {
                // Onleesbare/afgeschermde map: overslaan en doorgaan, net als SVGViewer.
                continue;
            }
            finally
            {
                foldersScanned++;
                lastReportedFolder = currentPath;
            }

            if (progress != null && foldersScanned % ProgressReportIntervalFolders == 0)
            {
                progress.Report(new FontDriveScanProgress(
                    normalizedRoot,
                    foldersScanned,
                    index.Files.Count,
                    lastReportedFolder));
            }
        }

        index.TotalFoldersScanned = foldersScanned;

        progress?.Report(new FontDriveScanProgress(
            normalizedRoot,
            foldersScanned,
            index.Files.Count,
            lastReportedFolder));

        return index;
    }
}
