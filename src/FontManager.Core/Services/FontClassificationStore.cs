using Microsoft.Data.Sqlite;
using FontManager.Core.Models;

namespace FontManager.Core.Services;

/// <summary>Classificatie van één fontfamilie: hoofdcategorie + licentietype, elk met een vlag
/// die aangeeft of de gebruiker dit zelf heeft ingesteld (in plaats van een automatisch
/// voorstel).</summary>
public sealed record FontClassification(
    FontCategory MainCategory,
    bool IsMainCategoryManual,
    FontLicenseType LicenseType,
    bool IsLicenseTypeManual);

/// <summary>
/// Bewaart de classificatie (hoofdcategorie + licentietype) per fontfamilie in een lokale
/// SQLite-database — zie §5/§12 van het ontwerp: Fase 2 stapt hiermee voor het eerst over van de
/// JSON-instellingen naar SQLite voor deze nieuwe, relationele gegevens.
/// </summary>
/// <remarks>
/// Bewust rechtstreeks via Microsoft.Data.Sqlite in plaats van EF Core: het schema is voor nu één
/// simpele tabel, en dit vermijdt een afhankelijkheid van de `dotnet-ef`-tooling (niet
/// gegarandeerd aanwezig op elke ontwikkelmachine) voor iets dat met een paar handmatige
/// SQL-statements net zo goed werkt. Toekomstige Fase 2-onderdelen (tags, projecten) kunnen
/// gewoon extra tabellen toevoegen via dezelfde "CREATE TABLE IF NOT EXISTS"-aanpak; mocht het
/// schema later veel complexer worden (echte many-to-many-relaties met cascade-gedrag), dan is
/// alsnog overstappen op EF Core een optie.
/// </remarks>
public sealed class FontClassificationStore
{
    private readonly string _connectionString;
    private readonly object _lock = new();

    public FontClassificationStore()
        : this(GetDefaultDatabasePath())
    {
    }

    public FontClassificationStore(string databasePath)
    {
        var folder = System.IO.Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(folder))
        {
            System.IO.Directory.CreateDirectory(folder);
        }

        // Pooling bewust uit: zonder dit houdt Microsoft.Data.Sqlite een achtergrondverbinding
        // naar het .db-bestand open na Dispose(), wat het bestand gedurende de hele sessie
        // vergrendelt (bv. voor testopruiming, of een toekomstige "database verplaatsen"-actie).
        // Voor het lage aanroepvolume van deze store (enkele queries per fontfamilie bij een
        // herscan) is het kleine overhead van steeds opnieuw verbinden verwaarloosbaar.
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        EnsureSchema();
    }

    private static string GetDefaultDatabasePath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return System.IO.Path.Combine(appData, "FontManager", "fontmanager.db");
    }

    private void EnsureSchema()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE IF NOT EXISTS FontClassifications (
                FamilyName TEXT PRIMARY KEY,
                MainCategory TEXT NOT NULL,
                IsMainCategoryManual INTEGER NOT NULL,
                LicenseType TEXT NOT NULL,
                IsLicenseTypeManual INTEGER NOT NULL,
                UpdatedUtc TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>
    /// Geeft de classificatie voor <paramref name="familyName"/>. Een handmatig ingesteld veld
    /// (<c>IsMainCategoryManual</c>/<c>IsLicenseTypeManual</c> = true) komt uit de database en
    /// blijft daarna altijd behouden. Een veld dat nog NIET handmatig is ingesteld wordt bij elke
    /// aanroep vers herberekend via de heuristiek — ook als er al een databaserij bestaat (bv.
    /// omdat het ándere veld van deze familie al eens handmatig is gezet, zie <see cref="Upsert"/>)
    /// — zodat een later verbeterde heuristiek altijd een nieuw voorstel geeft in plaats van vast
    /// te zitten aan een eerder toevallig opgeslagen placeholder-waarde.
    /// </summary>
    /// <param name="familyName">Familienaam waarvoor de classificatie wordt opgezocht.</param>
    /// <param name="suggestLicenseType">
    /// Levert (lazy, alleen aangeroepen als het licentietype nog geen handmatige keuze is) een
    /// voorstel voor het licentietype op basis van het fontbestand zelf — zie
    /// <see cref="FontLicenseHeuristic"/>. Optioneel omdat deze store zelf geen toegang heeft tot
    /// het fontbestand; de aanroeper (die wél een <c>GlyphTypeface</c> kan opbouwen) geeft de
    /// heuristiek mee. Ontbreekt deze parameter, dan blijft een nog niet-geclassificeerd
    /// licentietype gewoon <see cref="FontLicenseType.Unknown"/>.
    /// </param>
    public FontClassification GetOrSuggest(string familyName, Func<FontLicenseType>? suggestLicenseType = null)
    {
        FontCategory storedCategory = FontCategory.Unclassified;
        var isCategoryManual = false;
        FontLicenseType storedLicense = FontLicenseType.Unknown;
        var isLicenseManual = false;

        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT MainCategory, IsMainCategoryManual, LicenseType, IsLicenseTypeManual " +
                "FROM FontClassifications WHERE FamilyName = $familyName;";
            command.Parameters.AddWithValue("$familyName", familyName);

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                storedCategory = ParseCategory(reader.GetString(0));
                isCategoryManual = reader.GetInt64(1) != 0;
                storedLicense = ParseLicenseType(reader.GetString(2));
                isLicenseManual = reader.GetInt64(3) != 0;
            }
        }

        var category = isCategoryManual ? storedCategory : FontCategoryHeuristic.Suggest(familyName);
        var licenseType = isLicenseManual ? storedLicense : (suggestLicenseType?.Invoke() ?? FontLicenseType.Unknown);

        return new FontClassification(category, isCategoryManual, licenseType, isLicenseManual);
    }

    /// <summary>Slaat een door de gebruiker gekozen hoofdcategorie op — blijft daarna behouden bij een herscan.</summary>
    public void SetMainCategory(string familyName, FontCategory category) =>
        Upsert(familyName, mainCategory: category, isMainCategoryManual: true, licenseType: null, isLicenseTypeManual: null);

    /// <summary>Slaat een door de gebruiker gekozen licentietype op — blijft daarna behouden bij een herscan.</summary>
    public void SetLicenseType(string familyName, FontLicenseType licenseType) =>
        Upsert(familyName, mainCategory: null, isMainCategoryManual: null, licenseType: licenseType, isLicenseTypeManual: true);

    private void Upsert(
        string familyName,
        FontCategory? mainCategory,
        bool? isMainCategoryManual,
        FontLicenseType? licenseType,
        bool? isLicenseTypeManual)
    {
        lock (_lock)
        {
            // Monitor-locks zijn reentrant per thread, dus deze geneste aanroep is veilig.
            var current = GetOrSuggest(familyName);

            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO FontClassifications
                    (FamilyName, MainCategory, IsMainCategoryManual, LicenseType, IsLicenseTypeManual, UpdatedUtc)
                VALUES
                    ($familyName, $mainCategory, $isMainCategoryManual, $licenseType, $isLicenseTypeManual, $updatedUtc)
                ON CONFLICT(FamilyName) DO UPDATE SET
                    MainCategory = excluded.MainCategory,
                    IsMainCategoryManual = excluded.IsMainCategoryManual,
                    LicenseType = excluded.LicenseType,
                    IsLicenseTypeManual = excluded.IsLicenseTypeManual,
                    UpdatedUtc = excluded.UpdatedUtc;
                """;

            command.Parameters.AddWithValue("$familyName", familyName);
            command.Parameters.AddWithValue("$mainCategory", (mainCategory ?? current.MainCategory).ToString());
            command.Parameters.AddWithValue("$isMainCategoryManual", (isMainCategoryManual ?? current.IsMainCategoryManual) ? 1 : 0);
            command.Parameters.AddWithValue("$licenseType", (licenseType ?? current.LicenseType).ToString());
            command.Parameters.AddWithValue("$isLicenseTypeManual", (isLicenseTypeManual ?? current.IsLicenseTypeManual) ? 1 : 0);
            command.Parameters.AddWithValue("$updatedUtc", DateTime.UtcNow.ToString("o"));

            command.ExecuteNonQuery();
        }
    }

    private static FontCategory ParseCategory(string value) =>
        Enum.TryParse<FontCategory>(value, out var category) ? category : FontCategory.Unclassified;

    private static FontLicenseType ParseLicenseType(string value) =>
        Enum.TryParse<FontLicenseType>(value, out var licenseType) ? licenseType : FontLicenseType.Unknown;
}
