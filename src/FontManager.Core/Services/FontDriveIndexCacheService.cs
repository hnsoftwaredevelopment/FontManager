using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace FontManager.Core.Services;

/// <summary>
/// Eén opgeslagen cache-item: de laatst bekende inhoud van een schijfscan voor
/// een specifieke hoofdmap op een specifiek volume. Het volume-serienummer wordt
/// meegenomen zodat de cache automatisch ongeldig wordt als een externe schijf
/// of USB-stick is verwisseld (zelfde patroon als SVGViewer's ScanIndexCacheService).
/// </summary>
public sealed class FontDriveIndexCacheEntry
{
    public string RootPath { get; set; } = string.Empty;
    public uint VolumeSerialNumber { get; set; }
    public DateTimeOffset LastScannedUtc { get; set; }
    public Dictionary<string, FontFileMetadataDto> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Serialiseerbare weergave van <see cref="FontFileMetadata"/> (record structs serialiseren prima met System.Text.Json, maar een expliciete DTO houdt het cacheformaat stabiel als het model wijzigt).</summary>
public sealed class FontFileMetadataDto
{
    public string FamilyName { get; set; } = string.Empty;
    public string FaceName { get; set; } = string.Empty;
    public int Weight { get; set; }
    public string WeightLabel { get; set; } = string.Empty;
    public bool IsItalic { get; set; }
    public string StretchLabel { get; set; } = string.Empty;
    public string FileFormat { get; set; } = string.Empty;
}

/// <summary>
/// Persisteert de resultaten van schijfscans naar font-bestanden, zodat de app
/// bij een herstart niet meteen elke gekoppelde map opnieuw volledig moet
/// doorzoeken. Mirror van SVGViewer's ScanIndexCacheService: JSON-bestand onder
/// %AppData%\FontManager, gekeyed op genormaliseerd pad + volume-serienummer
/// (via GetVolumeInformation), met een maximumaantal bewaarde scopes zodat het
/// cachebestand niet ongelimiteerd groeit.
/// </summary>
public sealed class FontDriveIndexCacheService
{
    private const int MaxCachedScopes = 8;

    private static readonly string CacheFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FontManager",
        "font-scan-cache.json");

    private readonly object _lock = new();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeInformation(
        string rootPathName,
        System.Text.StringBuilder volumeNameBuffer,
        int volumeNameSize,
        out uint volumeSerialNumber,
        out uint maximumComponentLength,
        out uint fileSystemFlags,
        System.Text.StringBuilder fileSystemNameBuffer,
        int fileSystemNameSize);

    /// <summary>
    /// Bepaalt het volume-serienummer van de schijf waarop <paramref name="path"/> zich bevindt.
    /// Retourneert 0 als dit niet kan worden bepaald (bijv. een netwerkpad).
    /// </summary>
    public static uint GetVolumeSerialNumber(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrWhiteSpace(root))
            {
                return 0;
            }

            var volumeName = new System.Text.StringBuilder(261);
            var fileSystemName = new System.Text.StringBuilder(261);

            var success = GetVolumeInformation(
                root,
                volumeName,
                volumeName.Capacity,
                out var serialNumber,
                out _,
                out _,
                fileSystemName,
                fileSystemName.Capacity);

            return success ? serialNumber : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Probeert een eerder opgeslagen index te laden voor deze hoofdmap + volume-combinatie.</summary>
    public bool TryLoad(string rootPath, out DiscoveredFontIndex index)
    {
        index = new DiscoveredFontIndex { RootPath = FontFileScanner.NormalizeFolderPath(rootPath) };

        lock (_lock)
        {
            var entries = ReadAllEntries();
            var normalizedRoot = FontFileScanner.NormalizeFolderPath(rootPath);
            var currentSerial = GetVolumeSerialNumber(normalizedRoot);

            var match = entries.FirstOrDefault(e =>
                string.Equals(e.RootPath, normalizedRoot, StringComparison.OrdinalIgnoreCase)
                && e.VolumeSerialNumber == currentSerial);

            if (match == null)
            {
                return false;
            }

            foreach (var kvp in match.Files)
            {
                index.Files[kvp.Key] = new FontFileMetadata(
                    kvp.Value.FamilyName,
                    kvp.Value.FaceName,
                    kvp.Value.Weight,
                    kvp.Value.WeightLabel,
                    kvp.Value.IsItalic,
                    kvp.Value.StretchLabel,
                    kvp.Value.FileFormat);
            }

            return true;
        }
    }

    /// <summary>Slaat de meegegeven index op, en verwijdert desnoods de oudste scope als de limiet wordt overschreden.</summary>
    public void Save(DiscoveredFontIndex index)
    {
        if (string.IsNullOrWhiteSpace(index.RootPath))
        {
            return;
        }

        lock (_lock)
        {
            var entries = ReadAllEntries();
            var normalizedRoot = FontFileScanner.NormalizeFolderPath(index.RootPath);
            var serial = GetVolumeSerialNumber(normalizedRoot);

            entries.RemoveAll(e =>
                string.Equals(e.RootPath, normalizedRoot, StringComparison.OrdinalIgnoreCase)
                && e.VolumeSerialNumber == serial);

            var entry = new FontDriveIndexCacheEntry
            {
                RootPath = normalizedRoot,
                VolumeSerialNumber = serial,
                LastScannedUtc = DateTimeOffset.UtcNow,
            };

            foreach (var kvp in index.Files)
            {
                entry.Files[kvp.Key] = new FontFileMetadataDto
                {
                    FamilyName = kvp.Value.FamilyName,
                    FaceName = kvp.Value.FaceName,
                    Weight = kvp.Value.Weight,
                    WeightLabel = kvp.Value.WeightLabel,
                    IsItalic = kvp.Value.IsItalic,
                    StretchLabel = kvp.Value.StretchLabel,
                    FileFormat = kvp.Value.FileFormat,
                };
            }

            entries.Add(entry);

            // Oudste scopes eerst weggooien als de limiet wordt overschreden.
            while (entries.Count > MaxCachedScopes)
            {
                var oldest = entries.OrderBy(e => e.LastScannedUtc).First();
                entries.Remove(oldest);
            }

            WriteAllEntries(entries);
        }
    }

    private List<FontDriveIndexCacheEntry> ReadAllEntries()
    {
        try
        {
            if (!File.Exists(CacheFilePath))
            {
                return new List<FontDriveIndexCacheEntry>();
            }

            var json = File.ReadAllText(CacheFilePath);
            var entries = JsonSerializer.Deserialize<List<FontDriveIndexCacheEntry>>(json);
            return entries ?? new List<FontDriveIndexCacheEntry>();
        }
        catch (Exception)
        {
            // Corrupt of onleesbaar cachebestand: gewoon opnieuw beginnen.
            return new List<FontDriveIndexCacheEntry>();
        }
    }

    private void WriteAllEntries(List<FontDriveIndexCacheEntry> entries)
    {
        try
        {
            var directory = Path.GetDirectoryName(CacheFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(CacheFilePath, json);
        }
        catch (Exception)
        {
            // Cache schrijven is best-effort; falen mag de scan-flow niet blokkeren.
        }
    }
}
