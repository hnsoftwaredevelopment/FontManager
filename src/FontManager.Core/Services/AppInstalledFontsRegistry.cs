using System.IO;
using System.Text.Json;

namespace FontManager.Core.Services;

/// <summary>
/// Onthoudt welke fonts FontManager zelf voor de huidige gebruiker heeft geïnstalleerd.
/// </summary>
/// <remarks>
/// De generieke installatie-scope-detectie in <see cref="FontScanService"/> is een heuristiek:
/// ze probeert de naam van een font terug te vinden in de Windows-registry. Voor fonts die de
/// gebruiker via déze app heeft geïnstalleerd, willen we dat echter met zekerheid weten — een
/// kleine afwijking in de registernaam mag er nooit toe leiden dat de "Verwijderen"-knop
/// onterecht uitgeschakeld blijft voor een font dat de app zelf net heeft geplaatst. Deze klasse
/// is dat kleine, betrouwbare vangnet, los van de heuristiek.
/// </remarks>
public sealed class AppInstalledFontsRegistry
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private Dictionary<string, string> _familyNameToFilePath = new(StringComparer.OrdinalIgnoreCase);

    public AppInstalledFontsRegistry()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FontManager",
            "app-installed-fonts.json"))
    {
    }

    public AppInstalledFontsRegistry(string filePath)
    {
        _filePath = filePath;
        Load();
    }

    /// <summary>Registreert dat de app <paramref name="familyName"/> zojuist heeft geïnstalleerd.</summary>
    public void RecordInstalled(string familyName, string filePath)
    {
        lock (_lock)
        {
            _familyNameToFilePath[familyName] = filePath;
            Save();
        }
    }

    /// <summary>Verwijdert alle registraties die naar dit bestandspad verwijzen.</summary>
    public void RecordRemoved(string? filePath)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            return;
        }

        lock (_lock)
        {
            var keysToRemove = _familyNameToFilePath
                .Where(kvp => string.Equals(kvp.Value, filePath, StringComparison.OrdinalIgnoreCase))
                .Select(kvp => kvp.Key)
                .ToList();

            foreach (var key in keysToRemove)
            {
                _familyNameToFilePath.Remove(key);
            }

            Save();
        }
    }

    /// <summary>True als deze familienaam of dit bestandspad door FontManager zelf is geïnstalleerd.</summary>
    public bool IsAppInstalled(string familyName, string? filePath)
    {
        lock (_lock)
        {
            if (_familyNameToFilePath.ContainsKey(familyName))
            {
                return true;
            }

            return !string.IsNullOrEmpty(filePath) &&
                   _familyNameToFilePath.Values.Any(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Geeft het door de app onthouden bestandspad voor deze familienaam, indien bekend.</summary>
    public string? TryGetFilePath(string familyName)
    {
        lock (_lock)
        {
            return _familyNameToFilePath.TryGetValue(familyName, out var path) ? path : null;
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var json = File.ReadAllText(_filePath);
                var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (loaded is not null)
                {
                    _familyNameToFilePath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var migratedAnyKey = false;

                    foreach (var kvp in loaded)
                    {
                        var normalizedKey = NormalizeLegacyKey(kvp.Key);

                        // Zie §12.30: FontInstallService.ReadFontNames viel voorheen bij sommige
                        // fonts (met name Microsoft 365-"cloud fonts", §12.26) terug op de kale
                        // bestandsnaam als familienaam, omdat de toenmalige naamroute (GlyphTypeface)
                        // voor die bestanden geen bruikbare naam opleverde. Zo'n vermelding is
                        // herkenbaar doordat de sleutel exact gelijk is aan de bestandsnaam (zonder
                        // extensie) van het bijbehorende pad. Nu de installatieroute is gecorrigeerd
                        // (zie FontInstallService.ReadFontNames), wordt zo'n bestaande, foutieve
                        // registratie hier automatisch hersteld naar de echte naam, zodat de
                        // gebruiker deze fonts niet zelf hoeft te verwijderen en opnieuw te
                        // installeren om er weer een leesbare naam voor terug te krijgen.
                        var repairedKey = normalizedKey;
                        if (File.Exists(kvp.Value) &&
                            string.Equals(normalizedKey, Path.GetFileNameWithoutExtension(kvp.Value), StringComparison.OrdinalIgnoreCase) &&
                            OpenTypeFontMetadataReader.TryRead(kvp.Value, out var metadata) &&
                            !string.IsNullOrWhiteSpace(metadata.FamilyName) &&
                            !string.Equals(metadata.FamilyName, normalizedKey, StringComparison.OrdinalIgnoreCase))
                        {
                            repairedKey = metadata.FamilyName;
                        }

                        if (!string.Equals(repairedKey, kvp.Key, StringComparison.Ordinal))
                        {
                            migratedAnyKey = true;
                        }

                        _familyNameToFilePath[repairedKey] = kvp.Value;
                    }

                    if (migratedAnyKey)
                    {
                        // Een eerdere versie sloeg per ongeluk de "registervriendelijke" naam op
                        // (met " (TrueType)"/" (OpenType)"-achtervoegsel) in plaats van de schone
                        // familienaam, waardoor de match met FontScanService's WPF-scan altijd
                        // faalde. Migreer bestaande registraties automatisch, zodat een al eerder
                        // via de app geïnstalleerd font niet opnieuw geïnstalleerd hoeft te worden
                        // om de "Verwijderen"-knop te laten werken.
                        Save();
                    }
                }
            }
        }
        catch (Exception)
        {
            // Beschadigd of ontbrekend bestand: gewoon met een lege registratie starten.
        }
    }

    private static string NormalizeLegacyKey(string familyName)
    {
        foreach (var suffix in new[] { " (TrueType)", " (OpenType)" })
        {
            if (familyName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return familyName[..^suffix.Length];
            }
        }

        return familyName;
    }

    private void Save()
    {
        try
        {
            var folder = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            var json = JsonSerializer.Serialize(_familyNameToFilePath, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_filePath, json);
        }
        catch (Exception)
        {
            // Best-effort: als opslaan niet lukt, blijft de in-memory registratie deze sessie werken.
        }
    }
}
