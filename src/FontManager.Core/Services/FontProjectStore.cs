using Microsoft.Data.Sqlite;
using FontManager.Core.Models;

namespace FontManager.Core.Services;

/// <summary>
/// Bewaart projecten en de koppeling ervan aan fontfamilies, inclusief per koppeling een vrije set
/// "gebruikscontext"-labels (bv. "Applicatie Header", "Help teksten") en, sinds §12.19, een
/// optionele projectmap per project (voor de "Kopieer naar projectmap"-knop). Zie §12.18/§12.19:
/// het tweede en derde Fase 2-increment, na tags (§12.16/§12.17). Zelfde database en aanpak als
/// <see cref="FontTagStore"/>: rechtstreeks via Microsoft.Data.Sqlite met handgeschreven SQL, geen
/// EF Core (zie de toelichting bij §12.11).
/// </summary>
/// <remarks>
/// Drie tabellen: <c>Projects</c> (de catalogus, met een optionele <c>Directory</c>-kolom),
/// <c>ProjectFonts</c> (n:n-koppeling project ↔ familie) en <c>ProjectFontUsages</c> (vrije
/// tekstlabels per (project, familie)-koppeling — een familie kan binnen hetzelfde project op
/// meerdere plekken tegelijk gebruikt worden, bv. zowel in de Header als in Help-teksten).
/// <c>PRAGMA foreign_keys = ON</c> (per verbinding, zie <see cref="OpenConnection"/>) zorgt dat het
/// verwijderen van een project, of het loskoppelen van een familie, via <c>ON DELETE CASCADE</c>
/// automatisch ook de bijbehorende gebruikslabels opruimt (SQLite ondersteunt cascades over
/// meerdere niveaus in één statement).
///
/// Bewust ANDERS dan <see cref="FontTagStore.RemoveTagFromFamily"/>: een project dat geen enkele
/// gekoppelde familie meer heeft, wordt NIET automatisch verwijderd (zie <see cref="RemoveFamilyFromProject"/>).
/// Een tag is een informeel, impliciet label — een project is een bewust aangemaakte, benoemde
/// entiteit (Herberts eigen voorbeeld: "het project FontManager") die ook tijdelijk zonder
/// gekoppelde fonts moet kunnen blijven bestaan.
///
/// De <c>Directory</c>-kolom (§12.19) is de eerste schema-wijziging van een tabel die al in
/// productie was bij Herbert — <see cref="EnsureDirectoryColumnExists"/> zet hem er via
/// <c>ALTER TABLE</c> bij als hij nog ontbreekt, zodat zijn bestaande database met projecten niet
/// stuk gaat. Toekomstige kolomtoevoegingen kunnen hetzelfde "controleer via PRAGMA table_info,
/// ALTER TABLE indien nodig"-patroon hergebruiken.
/// </remarks>
public sealed class FontProjectStore
{
    private readonly string _connectionString;
    private readonly object _lock = new();

    public FontProjectStore()
        : this(GetDefaultDatabasePath())
    {
    }

    public FontProjectStore(string databasePath)
    {
        var folder = System.IO.Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(folder))
        {
            System.IO.Directory.CreateDirectory(folder);
        }

        // Pooling bewust uit — zelfde reden als FontTagStore/FontClassificationStore.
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
            CREATE TABLE IF NOT EXISTS Projects (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                Description TEXT NULL,
                CreatedUtc TEXT NOT NULL,
                Directory TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS ProjectFonts (
                ProjectId INTEGER NOT NULL REFERENCES Projects(Id) ON DELETE CASCADE,
                FamilyName TEXT NOT NULL COLLATE NOCASE,
                PRIMARY KEY (ProjectId, FamilyName)
            );

            CREATE TABLE IF NOT EXISTS ProjectFontUsages (
                ProjectId INTEGER NOT NULL,
                FamilyName TEXT NOT NULL COLLATE NOCASE,
                UsageText TEXT NOT NULL COLLATE NOCASE,
                PRIMARY KEY (ProjectId, FamilyName, UsageText),
                FOREIGN KEY (ProjectId, FamilyName) REFERENCES ProjectFonts(ProjectId, FamilyName) ON DELETE CASCADE
            );
            """;
        command.ExecuteNonQuery();

        // Een Projects-tabel die al bestond vóór §12.19 heeft de Directory-kolom nog niet — de
        // CREATE TABLE IF NOT EXISTS hierboven raakt zo'n al bestaande tabel niet aan.
        EnsureDirectoryColumnExists(connection);
    }

    private static void EnsureDirectoryColumnExists(SqliteConnection connection)
    {
        var hasDirectoryColumn = false;

        using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(Projects);";
            using var reader = check.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "Directory", StringComparison.OrdinalIgnoreCase))
                {
                    hasDirectoryColumn = true;
                    break;
                }
            }
        }

        if (!hasDirectoryColumn)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE Projects ADD COLUMN Directory TEXT NULL;";
            alter.ExecuteNonQuery();
        }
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

    /// <summary>Alle bestaande projecten, alfabetisch gesorteerd — voor de "bestaande projecten"-suggestie in de UI.</summary>
    public IReadOnlyList<Project> GetAllProjects()
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Name, Description, CreatedUtc, Directory FROM Projects ORDER BY Name COLLATE NOCASE;";

            using var reader = command.ExecuteReader();
            var results = new List<Project>();
            while (reader.Read())
            {
                results.Add(ReadProject(reader));
            }

            return results;
        }
    }

    /// <summary>
    /// Alle projectkoppelingen per familie in één keer opgehaald, inclusief de gebruikslabels per
    /// koppeling — bewust twee queries in totaal (nooit één per familie), zodat het opbouwen van de
    /// fontlijst niet honderden losse database-roundtrips kost. Zelfde reden als
    /// <see cref="FontTagStore.GetTagsByFamily"/>.
    /// </summary>
    public IReadOnlyDictionary<string, List<ProjectMembership>> GetProjectsByFamily()
    {
        lock (_lock)
        {
            using var connection = OpenConnection();

            var usagesByProjectAndFamily = new Dictionary<(int ProjectId, string FamilyName), List<string>>();
            using (var usageCommand = connection.CreateCommand())
            {
                usageCommand.CommandText =
                    "SELECT ProjectId, FamilyName, UsageText FROM ProjectFontUsages ORDER BY UsageText COLLATE NOCASE;";
                using var usageReader = usageCommand.ExecuteReader();
                while (usageReader.Read())
                {
                    var key = (usageReader.GetInt32(0), usageReader.GetString(1));
                    if (!usagesByProjectAndFamily.TryGetValue(key, out var list))
                    {
                        list = new List<string>();
                        usagesByProjectAndFamily[key] = list;
                    }

                    list.Add(usageReader.GetString(2));
                }
            }

            using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT pf.FamilyName, p.Id, p.Name, p.Description, p.CreatedUtc, p.Directory
                FROM ProjectFonts pf
                JOIN Projects p ON p.Id = pf.ProjectId
                ORDER BY p.Name COLLATE NOCASE;
                """;

            using var reader = command.ExecuteReader();
            var results = new Dictionary<string, List<ProjectMembership>>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
            {
                var familyName = reader.GetString(0);
                var project = new Project(
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    ParseUtc(reader.GetString(4)),
                    reader.IsDBNull(5) ? null : reader.GetString(5));

                var usages = usagesByProjectAndFamily.TryGetValue((project.Id, familyName), out var u)
                    ? u
                    : new List<string>();

                if (!results.TryGetValue(familyName, out var list))
                {
                    list = new List<ProjectMembership>();
                    results[familyName] = list;
                }

                list.Add(new ProjectMembership(project, usages));
            }

            return results;
        }
    }

    /// <summary>
    /// Geeft het project met deze naam terug, of maakt het aan als het nog niet bestaat (niet-
    /// hoofdlettergevoelig). Idempotent, zelfde reden als <see cref="FontTagStore.GetOrCreateTag"/>:
    /// de gebruiker hoeft niet zelf te onthouden of een project al bestaat.
    /// </summary>
    public Project GetOrCreateProject(string name, string? description = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Projectnaam mag niet leeg zijn.", nameof(name));
        }

        var trimmedName = name.Trim();

        lock (_lock)
        {
            using var connection = OpenConnection();

            using (var select = connection.CreateCommand())
            {
                select.CommandText = "SELECT Id, Name, Description, CreatedUtc, Directory FROM Projects WHERE Name = $name;";
                select.Parameters.AddWithValue("$name", trimmedName);

                using var reader = select.ExecuteReader();
                if (reader.Read())
                {
                    return ReadProject(reader);
                }
            }

            var createdUtc = DateTime.UtcNow;

            using var insert = connection.CreateCommand();
            insert.CommandText =
                "INSERT INTO Projects (Name, Description, CreatedUtc) VALUES ($name, $description, $createdUtc); SELECT last_insert_rowid();";
            insert.Parameters.AddWithValue("$name", trimmedName);
            insert.Parameters.AddWithValue("$description", (object?)description ?? DBNull.Value);
            insert.Parameters.AddWithValue("$createdUtc", createdUtc.ToString("O"));

            var newId = (long)insert.ExecuteScalar()!;
            return new Project((int)newId, trimmedName, description, createdUtc);
        }
    }

    /// <summary>
    /// Hernoemt een project (zie §12.23: het projectbeheerscherm). De <c>Name</c>-kolom is
    /// <c>UNIQUE COLLATE NOCASE</c>, dus een poging om te hernoemen naar een naam die (niet-
    /// hoofdlettergevoelig) al bestaat, gooit een <see cref="SqliteException"/> — de aanroeper
    /// vangt die op en toont een gebruiksvriendelijke foutmelding in plaats van de naam stilzwijgend
    /// te negeren of de bestaande rij te overschrijven.
    /// </summary>
    public void RenameProject(int projectId, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            throw new ArgumentException("Projectnaam mag niet leeg zijn.", nameof(newName));
        }

        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Projects SET Name = $name WHERE Id = $id;";
            command.Parameters.AddWithValue("$name", newName.Trim());
            command.Parameters.AddWithValue("$id", projectId);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Verwijdert een project volledig (uit de catalogus, alle gekoppelde families en hun
    /// gebruikslabels) — sinds §12.23 bereikbaar vanuit het projectbeheerscherm.</summary>
    public void DeleteProject(int projectId)
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Projects WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", projectId);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Koppelt een familie aan een project. Geen effect als de koppeling al bestaat.</summary>
    public void AddFamilyToProject(string familyName, int projectId)
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText =
                "INSERT OR IGNORE INTO ProjectFonts (ProjectId, FamilyName) VALUES ($projectId, $familyName);";
            command.Parameters.AddWithValue("$projectId", projectId);
            command.Parameters.AddWithValue("$familyName", familyName);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Ontkoppelt een familie van een project. Ruimt via <c>ON DELETE CASCADE</c> meteen ook alle
    /// gebruikslabels van díe specifieke koppeling op. Het project zelf blijft altijd bestaan, ook
    /// als dit de laatste gekoppelde familie was — zie de klassecommentaren hierboven.
    /// </summary>
    public void RemoveFamilyFromProject(string familyName, int projectId)
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText =
                "DELETE FROM ProjectFonts WHERE ProjectId = $projectId AND FamilyName = $familyName;";
            command.Parameters.AddWithValue("$projectId", projectId);
            command.Parameters.AddWithValue("$familyName", familyName);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Voegt een gebruikscontext-label (bv. "Applicatie Header") toe aan een specifieke (familie,
    /// project)-koppeling. Geen effect als hetzelfde label al bestaat voor deze koppeling. De
    /// familie moet al aan het project gekoppeld zijn (zie <see cref="AddFamilyToProject"/>) —
    /// anders faalt de foreign-key-constraint naar <c>ProjectFonts</c>.
    /// </summary>
    public void AddUsageToFamilyProject(string familyName, int projectId, string usageText)
    {
        if (string.IsNullOrWhiteSpace(usageText))
        {
            throw new ArgumentException("Gebruikslabel mag niet leeg zijn.", nameof(usageText));
        }

        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText =
                "INSERT OR IGNORE INTO ProjectFontUsages (ProjectId, FamilyName, UsageText) VALUES ($projectId, $familyName, $usageText);";
            command.Parameters.AddWithValue("$projectId", projectId);
            command.Parameters.AddWithValue("$familyName", familyName);
            command.Parameters.AddWithValue("$usageText", usageText.Trim());
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Verwijdert één gebruikslabel van een specifieke (familie, project)-koppeling.</summary>
    public void RemoveUsageFromFamilyProject(string familyName, int projectId, string usageText)
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText =
                "DELETE FROM ProjectFontUsages WHERE ProjectId = $projectId AND FamilyName = $familyName AND UsageText = $usageText;";
            command.Parameters.AddWithValue("$projectId", projectId);
            command.Parameters.AddWithValue("$familyName", familyName);
            command.Parameters.AddWithValue("$usageText", usageText);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Stelt de projectmap in, of wist hem met <paramref name="directory"/> = <c>null</c> — zie
    /// §12.19: de map waarnaar de fontbestanden van dit project met één klik gekopieerd kunnen
    /// worden (bv. de resources-map van een C#-project). Geen validatie of de map bestaat: die
    /// komt altijd uit een mapkiezer, die dat al garandeert.
    /// </summary>
    public void SetProjectDirectory(int projectId, string? directory)
    {
        lock (_lock)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Projects SET Directory = $directory WHERE Id = $id;";
            command.Parameters.AddWithValue("$directory", (object?)directory ?? DBNull.Value);
            command.Parameters.AddWithValue("$id", projectId);
            command.ExecuteNonQuery();
        }
    }

    private static Project ReadProject(SqliteDataReader reader) => new(
        reader.GetInt32(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        ParseUtc(reader.GetString(3)),
        reader.IsDBNull(4) ? null : reader.GetString(4));

    private static DateTime ParseUtc(string value) =>
        DateTime.Parse(value, null, System.Globalization.DateTimeStyles.RoundtripKind);
}
