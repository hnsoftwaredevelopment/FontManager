using System.IO;
using FontManager.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FontManager.Tests;

/// <summary>
/// Elke test gebruikt een eigen tijdelijk SQLite-bestand, zodat tests elkaar niet kunnen
/// beïnvloeden en er niets achterblijft op de echte %AppData%-locatie — zelfde patroon als
/// <see cref="FontTagStoreTests"/>.
/// </summary>
public class FontProjectStoreTests : IDisposable
{
    private readonly string _databasePath;
    private readonly FontProjectStore _store;

    public FontProjectStoreTests()
    {
        _databasePath = Path.Combine(Path.GetTempPath(), $"fontmanager-projects-tests-{Guid.NewGuid():N}.db");
        _store = new FontProjectStore(_databasePath);
    }

    public void Dispose()
    {
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }
    }

    [Fact]
    public void GetOrCreateProject_CreatesNewProject_WhenNameDoesNotExistYet()
    {
        var project = _store.GetOrCreateProject("FontManager");

        Assert.Equal("FontManager", project.Name);
        Assert.True(project.Id > 0);
        Assert.Null(project.Description);
    }

    [Fact]
    public void GetOrCreateProject_ReturnsExistingProject_WhenCalledAgainWithSameName()
    {
        var first = _store.GetOrCreateProject("FontManager");
        var second = _store.GetOrCreateProject("FontManager");

        Assert.Equal(first.Id, second.Id);
        Assert.Single(_store.GetAllProjects());
    }

    [Fact]
    public void GetOrCreateProject_IsCaseInsensitive()
    {
        var first = _store.GetOrCreateProject("VACAM");
        var second = _store.GetOrCreateProject("vacam");

        Assert.Equal(first.Id, second.Id);
        Assert.Single(_store.GetAllProjects());
    }

    [Fact]
    public void GetOrCreateProject_ThrowsForEmptyName()
    {
        Assert.Throws<ArgumentException>(() => _store.GetOrCreateProject("   "));
    }

    [Fact]
    public void AddFamilyToProject_MakesProjectAppearInGetProjectsByFamily()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);

        var byFamily = _store.GetProjectsByFamily();

        Assert.True(byFamily.ContainsKey("Roboto"));
        Assert.Single(byFamily["Roboto"]);
        Assert.Equal("FontManager", byFamily["Roboto"][0].Project.Name);
        Assert.Empty(byFamily["Roboto"][0].Usages);
    }

    [Fact]
    public void GetProjectsByFamily_KeyLookupIsCaseInsensitive()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);

        var byFamily = _store.GetProjectsByFamily();

        Assert.True(byFamily.ContainsKey("ROBOTO"));
        Assert.True(byFamily.ContainsKey("roboto"));
    }

    [Fact]
    public void AddFamilyToProject_IsIdempotent_WhenCalledTwice()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);
        _store.AddFamilyToProject("Roboto", project.Id);

        var byFamily = _store.GetProjectsByFamily();

        Assert.Single(byFamily["Roboto"]);
    }

    [Fact]
    public void RemoveFamilyFromProject_RemovesOnlyThatFamilysCoupling()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);
        _store.AddFamilyToProject("Open Sans", project.Id);

        _store.RemoveFamilyFromProject("Roboto", project.Id);

        var byFamily = _store.GetProjectsByFamily();

        Assert.False(byFamily.ContainsKey("Roboto"));
        Assert.True(byFamily.ContainsKey("Open Sans"));
    }

    [Fact]
    public void RemoveFamilyFromProject_DoesNotDeleteTheProjectItself_EvenWhenItWasTheLastFamily()
    {
        // Bewust ANDERS dan FontTagStore.RemoveTagFromFamily (zie de klassecommentaren bij
        // FontProjectStore): een project is een bewust benoemde entiteit die moet kunnen
        // blijven bestaan, ook zonder (nog) gekoppelde fonts.
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);

        _store.RemoveFamilyFromProject("Roboto", project.Id);

        Assert.Single(_store.GetAllProjects());
    }

    [Fact]
    public void AddUsageToFamilyProject_MakesUsageAppearInGetProjectsByFamily()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);
        _store.AddUsageToFamilyProject("Roboto", project.Id, "Applicatie Header");

        var byFamily = _store.GetProjectsByFamily();

        Assert.Single(byFamily["Roboto"][0].Usages);
        Assert.Equal("Applicatie Header", byFamily["Roboto"][0].Usages[0]);
    }

    [Fact]
    public void AddUsageToFamilyProject_AllowsMultipleUsagesForSameCoupling()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);
        _store.AddUsageToFamilyProject("Roboto", project.Id, "Applicatie Header");
        _store.AddUsageToFamilyProject("Roboto", project.Id, "Help teksten");

        var byFamily = _store.GetProjectsByFamily();

        Assert.Equal(2, byFamily["Roboto"][0].Usages.Count);
    }

    [Fact]
    public void RemoveUsageFromFamilyProject_RemovesOnlyThatLabel()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);
        _store.AddUsageToFamilyProject("Roboto", project.Id, "Applicatie Header");
        _store.AddUsageToFamilyProject("Roboto", project.Id, "Help teksten");

        _store.RemoveUsageFromFamilyProject("Roboto", project.Id, "Applicatie Header");

        var byFamily = _store.GetProjectsByFamily();

        Assert.Single(byFamily["Roboto"][0].Usages);
        Assert.Equal("Help teksten", byFamily["Roboto"][0].Usages[0]);
    }

    [Fact]
    public void RemoveFamilyFromProject_CascadesAndRemovesItsUsages()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);
        _store.AddUsageToFamilyProject("Roboto", project.Id, "Applicatie Header");

        _store.RemoveFamilyFromProject("Roboto", project.Id);
        _store.AddFamilyToProject("Roboto", project.Id);

        var byFamily = _store.GetProjectsByFamily();

        // Opnieuw gekoppeld na het loskoppelen — de oude gebruikslabels mogen niet zijn blijven hangen.
        Assert.Empty(byFamily["Roboto"][0].Usages);
    }

    [Fact]
    public void DeleteProject_RemovesProjectAndAllItsFamilyCouplingsAndUsages()
    {
        var project = _store.GetOrCreateProject("Tijdelijk");
        _store.AddFamilyToProject("Roboto", project.Id);
        _store.AddUsageToFamilyProject("Roboto", project.Id, "Applicatie Header");

        _store.DeleteProject(project.Id);

        Assert.Empty(_store.GetAllProjects());
        Assert.Empty(_store.GetProjectsByFamily());
    }

    [Fact]
    public void SecondStoreInstance_ReadsPreviouslyPersistedProjectsAndUsages()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);
        _store.AddUsageToFamilyProject("Roboto", project.Id, "Applicatie Header");

        var reopened = new FontProjectStore(_databasePath);
        var byFamily = reopened.GetProjectsByFamily();

        Assert.True(byFamily.ContainsKey("Roboto"));
        Assert.Equal("FontManager", byFamily["Roboto"][0].Project.Name);
        Assert.Equal("Applicatie Header", byFamily["Roboto"][0].Usages[0]);
    }

    [Fact]
    public void GetOrCreateProject_DefaultsDirectoryToNull()
    {
        var project = _store.GetOrCreateProject("FontManager");

        Assert.Null(project.Directory);
    }

    [Fact]
    public void SetProjectDirectory_UpdatesDirectory_VisibleInGetAllProjects()
    {
        var project = _store.GetOrCreateProject("FontManager");

        _store.SetProjectDirectory(project.Id, @"C:\Dev\FontManager\Resources\Fonts");

        var updated = _store.GetAllProjects().Single(p => p.Id == project.Id);
        Assert.Equal(@"C:\Dev\FontManager\Resources\Fonts", updated.Directory);
    }

    [Fact]
    public void SetProjectDirectory_IsVisibleViaGetProjectsByFamily()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.AddFamilyToProject("Roboto", project.Id);
        _store.SetProjectDirectory(project.Id, @"C:\Dev\FontManager\Resources\Fonts");

        var byFamily = _store.GetProjectsByFamily();

        Assert.Equal(@"C:\Dev\FontManager\Resources\Fonts", byFamily["Roboto"][0].Project.Directory);
    }

    [Fact]
    public void SetProjectDirectory_ToNull_ClearsAnExistingDirectory()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.SetProjectDirectory(project.Id, @"C:\Dev\FontManager\Resources\Fonts");

        _store.SetProjectDirectory(project.Id, null);

        var updated = _store.GetAllProjects().Single(p => p.Id == project.Id);
        Assert.Null(updated.Directory);
    }

    [Fact]
    public void SetProjectDirectory_PersistsAcrossStoreReopen()
    {
        var project = _store.GetOrCreateProject("FontManager");
        _store.SetProjectDirectory(project.Id, @"C:\Dev\FontManager\Resources\Fonts");

        var reopened = new FontProjectStore(_databasePath);
        var updated = reopened.GetAllProjects().Single(p => p.Id == project.Id);

        Assert.Equal(@"C:\Dev\FontManager\Resources\Fonts", updated.Directory);
    }

    /// <summary>
    /// Regressietest voor de schema-migratie (zie §12.19 en de klassecommentaren bij
    /// <see cref="FontProjectStore"/>): dit is de EERSTE wijziging van een tabel die bij Herbert al
    /// in productie stond zonder de <c>Directory</c>-kolom (aangemaakt door een eerdere versie van
    /// deze store, vóór §12.19). We bouwen hier bewust handmatig, via kale SQL, exact het OUDE
    /// schema op een nieuw tijdelijk bestand, zetten er een rij in, en openen dat bestand dan met
    /// een NIEUWE <see cref="FontProjectStore"/>-instantie (die <c>EnsureDirectoryColumnExists</c>
    /// aanroept). Bestaande rijen moeten intact blijven en <c>Directory</c> moet voor die rij
    /// gewoon <c>null</c> teruggeven — dit bewijst dat de <c>ALTER TABLE ... ADD COLUMN</c> Herberts
    /// echte, al bestaande database niet stuk maakt.
    /// </summary>
    [Fact]
    public void FontProjectStore_MigratesOldSchemaWithoutDirectoryColumn_ExistingProjectsSurvive()
    {
        var oldSchemaPath = Path.Combine(Path.GetTempPath(), $"fontmanager-projects-migration-{Guid.NewGuid():N}.db");

        try
        {
            using (var connection = new SqliteConnection($"Data Source={oldSchemaPath};Pooling=false"))
            {
                connection.Open();

                using var create = connection.CreateCommand();
                create.CommandText = """
                    CREATE TABLE Projects (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                        Description TEXT NULL,
                        CreatedUtc TEXT NOT NULL
                    );
                    """;
                create.ExecuteNonQuery();

                using var insert = connection.CreateCommand();
                insert.CommandText =
                    "INSERT INTO Projects (Name, Description, CreatedUtc) VALUES ('FontManager', NULL, '2026-01-01T00:00:00Z');";
                insert.ExecuteNonQuery();
            }

            var migrated = new FontProjectStore(oldSchemaPath);
            var projects = migrated.GetAllProjects();

            Assert.Single(projects);
            Assert.Equal("FontManager", projects[0].Name);
            Assert.Null(projects[0].Directory);

            // Ook ná de migratie moet een nieuwe projectmap gewoon ingesteld kunnen worden.
            migrated.SetProjectDirectory(projects[0].Id, @"C:\Dev\FontManager\Resources\Fonts");
            var updated = migrated.GetAllProjects().Single();
            Assert.Equal(@"C:\Dev\FontManager\Resources\Fonts", updated.Directory);
        }
        finally
        {
            if (File.Exists(oldSchemaPath))
            {
                File.Delete(oldSchemaPath);
            }
        }
    }

    // Vanaf hier: §12.23 (projectbeheerscherm) — RenameProject en DeleteProject.

    [Fact]
    public void RenameProject_UpdatesName_VisibleInGetAllProjects()
    {
        var project = _store.GetOrCreateProject("Saga");

        _store.RenameProject(project.Id, "Saga - Ebook manager");

        var updated = _store.GetAllProjects().Single();
        Assert.Equal("Saga - Ebook manager", updated.Name);
        Assert.Equal(project.Id, updated.Id);
    }

    [Fact]
    public void RenameProject_ToNameOfAnotherExistingProject_ThrowsSqliteException()
    {
        _store.GetOrCreateProject("Saga");
        var other = _store.GetOrCreateProject("FontManager");

        Assert.Throws<SqliteException>(() => _store.RenameProject(other.Id, "saga"));
    }

    [Fact]
    public void RenameProject_IsVisibleViaGetProjectsByFamily()
    {
        var project = _store.GetOrCreateProject("Saga");
        _store.AddFamilyToProject("Bariol", project.Id);

        _store.RenameProject(project.Id, "Saga - Ebook manager");

        var membership = _store.GetProjectsByFamily()["Bariol"].Single();
        Assert.Equal("Saga - Ebook manager", membership.Project.Name);
    }

    [Fact]
    public void DeleteProject_RemovesProjectAndItsFamilyLinks()
    {
        var project = _store.GetOrCreateProject("Saga");
        _store.AddFamilyToProject("Bariol", project.Id);

        _store.DeleteProject(project.Id);

        Assert.Empty(_store.GetAllProjects());
        Assert.False(_store.GetProjectsByFamily().ContainsKey("Bariol"));
    }
}
