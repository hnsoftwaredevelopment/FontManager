using Microsoft.Data.Sqlite;
using FontManager.Core.Models;

namespace FontManager.Core.Services;

/// <summary>
/// Bewaart tags (eigen labels, bv. "Huisstijl", "Klant X") en de koppeling ervan aan
/// fontfamilies in dezelfde lokale SQLite-database als <see cref="FontClassificationStore"/> —
/// zie §12.16: het eerste Fase 2-increment na categorisatie/licentietype.
/// </summary>
/// <remarks>
/// Zelfde aanpak als <see cref="FontClassificationStore"/>: rechtstreeks via
/// Microsoft.Data.Sqlite met handgeschreven SQL, geen EF Core (zie de toelichting daar). Twee
/// tabellen: <c>Tags</c> (de catalogus van beschikbare tags) en <c>FamilyTags</c> (de n:n-koppeling
/// tussen een familienaam en een tag-id). Een tag kan aan meerdere families hangen en een familie
/// kan meerdere tags hebben. <c>PRAGMA foreign_keys = ON</c> wordt per verbinding gezet zodat het
/// verwijderen van een tag (<see cref="DeleteTag"/>) automatisch ook zijn koppelingen in
/// <c>FamilyTags</c> opruimt (ON DELETE CASCADE) — zonder die pragma negeert SQLite foreign-key-
/// constraints stilzwijgend.
/// </remarks>
public sealed class FontTagStore
{
    private readonly string _connectionString;
    private readonly object _lock = new();

    public FontTagStore()
        : this(GetDefaultDatabasePath())
    {
    }

    public FontTagStore(string databasePath)
    {
        var folder = System.IO.Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(folder))
        {
            System.IO.Directory.CreateDirectory(folder);
        }

        // Pooling bewust uit — zelfde reden als FontClassificationStore: voorkomt dat het
        // .db-bestand na Dispose() vergrendeld blijft tijdens tests of een toekomstige
        // "database verplaatsen"-actie.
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
            CREATE TABLE IF NOT EXISTS Tags (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                ColorHex TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS FamilyTags (
                FamilyName TEXT NOT NULL COLLATE NOCASE,
                TagId INTEGER NOT NULL REFERENCES Tags(Id) ON DELETE CASCADE,
                PRIMARY KEY (FamilyName, TagId)
            );
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();

        return connection;
    }

    /// <summary>Alle bestaande tags, alfabetisch gesorteerd — voor het vullen van een tag-kiezer in de UI.</summary>
    public IReadOnlyList<FontTag> GetAllTags()
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Name, ColorHex FROM Tags ORDER BY Name COLLATE NOCASE;";

            using var reader = command.ExecuteReader();
            var results = new List<FontTag>();
            while (reader.Read())
            {
                results.Add(ReadTag(reader));
            }

            return results;
        }
    }

    /// <summary>
    /// Alle tags per familie in één keer opgehaald — bewust ÉÉN query in plaats van één query per
    /// familie, zodat het opbouwen van de fontlijst (potentieel honderden families) niet
    /// honderden losse database-roundtrips kost. Familienamen zijn niet-hoofdlettergevoelig
    /// gesleuteld, consistent met hoe <c>MainViewModel.RebuildFamilies</c> families groepeert.
    /// </summary>
    public IReadOnlyDictionary<string, List<FontTag>> GetTagsByFamily()
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT ft.FamilyName, t.Id, t.Name, t.ColorHex
                FROM FamilyTags ft
                JOIN Tags t ON t.Id = ft.TagId
                ORDER BY t.Name COLLATE NOCASE;
                """;

            using var reader = command.ExecuteReader();
            var results = new Dictionary<string, List<FontTag>>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
            {
                var familyName = reader.GetString(0);
                var tag = new FontTag(reader.GetInt32(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3));

                if (!results.TryGetValue(familyName, out var list))
                {
                    list = new List<FontTag>();
                    results[familyName] = list;
                }

                list.Add(tag);
            }

            return results;
        }
    }

    /// <summary>
    /// Geeft de tag met deze naam terug, of maakt hem aan als hij nog niet bestaat (niet-
    /// hoofdlettergevoelig — "huisstijl" en "Huisstijl" zijn dezelfde tag). Idempotent: opnieuw
    /// aanroepen met dezelfde naam levert steeds dezelfde tag op, zodat de UI niet eerst zelf
    /// hoeft te controleren of een tag al bestaat voordat hij hem aan een familie koppelt.
    /// </summary>
    public FontTag GetOrCreateTag(string name, string? colorHex = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Tagnaam mag niet leeg zijn.", nameof(name));
        }

        var trimmedName = name.Trim();

        lock (_lock)
        {
            using var connection = OpenConnection();

            using (var select = connection.CreateCommand())
            {
                select.CommandText = "SELECT Id, Name, ColorHex FROM Tags WHERE Name = $name;";
                select.Parameters.AddWithValue("$name", trimmedName);

                using var reader = select.ExecuteReader();
                if (reader.Read())
                {
                    return ReadTag(reader);
                }
            }

            using var insert = connection.CreateCommand();
            insert.CommandText =
                "INSERT INTO Tags (Name, ColorHex) VALUES ($name, $colorHex); SELECT last_insert_rowid();";
            insert.Parameters.AddWithValue("$name", trimmedName);
            insert.Parameters.AddWithValue("$colorHex", (object?)colorHex ?? DBNull.Value);

            var newId = (long)insert.ExecuteScalar()!;
            return new FontTag((int)newId, trimmedName, colorHex);
        }
    }

    /// <summary>Verwijdert een tag volledig (uit de catalogus én van alle families waaraan hij hing).</summary>
    public void DeleteTag(int tagId)
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Tags WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", tagId);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Koppelt een tag aan een familie. Geen effect als de koppeling al bestaat.</summary>
    public void AddTagToFamily(string familyName, int tagId)
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText =
                "INSERT OR IGNORE INTO FamilyTags (FamilyName, TagId) VALUES ($familyName, $tagId);";
            command.Parameters.AddWithValue("$familyName", familyName);
            command.Parameters.AddWithValue("$tagId", tagId);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Ontkoppelt een tag van een familie. Blijft de tag daarna aan minstens één andere familie
    /// gekoppeld, dan blijft hij gewoon in de catalogus staan. Was dit de LAATSTE familie die de
    /// tag gebruikte, dan wordt de tag ook meteen zelf uit de catalogus verwijderd — zie Herberts
    /// feedback op 2026-08-19: hij verwachtte dat een tag die nergens meer aan hangt, ook niet
    /// meer in de lijst met beschikbare tags zou blijven staan. Gebruik <see cref="DeleteTag"/>
    /// rechtstreeks als een tag ook verwijderd moet worden terwijl hij nog wél aan andere
    /// families hangt (bv. vanuit een toekomstig tag-beheerscherm).
    /// </summary>
    public void RemoveTagFromFamily(string familyName, int tagId)
    {
        lock (_lock)
        {
            using var connection = OpenConnection();

            using (var delete = connection.CreateCommand())
            {
                delete.CommandText =
                    "DELETE FROM FamilyTags WHERE FamilyName = $familyName AND TagId = $tagId;";
                delete.Parameters.AddWithValue("$familyName", familyName);
                delete.Parameters.AddWithValue("$tagId", tagId);
                delete.ExecuteNonQuery();
            }

            using var countCommand = connection.CreateCommand();
            countCommand.CommandText = "SELECT COUNT(*) FROM FamilyTags WHERE TagId = $tagId;";
            countCommand.Parameters.AddWithValue("$tagId", tagId);
            var remainingCouplings = (long)countCommand.ExecuteScalar()!;

            if (remainingCouplings == 0)
            {
                using var deleteTag = connection.CreateCommand();
                deleteTag.CommandText = "DELETE FROM Tags WHERE Id = $tagId;";
                deleteTag.Parameters.AddWithValue("$tagId", tagId);
                deleteTag.ExecuteNonQuery();
            }
        }
    }

    private static FontTag ReadTag(SqliteDataReader reader) =>
        new(reader.GetInt32(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2));
}
