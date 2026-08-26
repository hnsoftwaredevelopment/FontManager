using System.IO;
using FontManager.Core.Models;
using FontManager.Core.Services;
using Xunit;

namespace FontManager.Tests;

/// <summary>
/// Elke test gebruikt een eigen tijdelijk SQLite-bestand, zodat tests elkaar niet kunnen
/// beïnvloeden en er niets achterblijft op de echte %AppData%-locatie.
/// </summary>
public class FontClassificationStoreTests : IDisposable
{
    private readonly string _databasePath;
    private readonly FontClassificationStore _store;

    public FontClassificationStoreTests()
    {
        _databasePath = Path.Combine(Path.GetTempPath(), $"fontmanager-tests-{Guid.NewGuid():N}.db");
        _store = new FontClassificationStore(_databasePath);
    }

    public void Dispose()
    {
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }
    }

    [Fact]
    public void GetOrSuggest_ReturnsHeuristicSuggestion_WhenNothingStoredYet()
    {
        var result = _store.GetOrSuggest("Consolas Mono");

        Assert.Equal(FontCategory.Monospace, result.MainCategory);
        Assert.False(result.IsMainCategoryManual);
        Assert.Equal(FontLicenseType.Unknown, result.LicenseType);
        Assert.False(result.IsLicenseTypeManual);
    }

    [Fact]
    public void SetMainCategory_PersistsAndOverridesSuggestion()
    {
        _store.SetMainCategory("A Glitch in Time", FontCategory.Script);

        var result = _store.GetOrSuggest("A Glitch in Time");

        Assert.Equal(FontCategory.Script, result.MainCategory);
        Assert.True(result.IsMainCategoryManual);
    }

    [Fact]
    public void SetLicenseType_DoesNotOverwriteAnAlreadyManualMainCategory()
    {
        _store.SetMainCategory("11S01 Tuesday", FontCategory.Display);

        _store.SetLicenseType("11S01 Tuesday", FontLicenseType.PersonalUse);

        var result = _store.GetOrSuggest("11S01 Tuesday");

        Assert.Equal(FontCategory.Display, result.MainCategory);
        Assert.True(result.IsMainCategoryManual);
        Assert.Equal(FontLicenseType.PersonalUse, result.LicenseType);
        Assert.True(result.IsLicenseTypeManual);
    }

    [Fact]
    public void SecondStoreInstance_ReadsPreviouslyPersistedClassification()
    {
        _store.SetMainCategory("Roboto", FontCategory.SansSerif);

        var reopened = new FontClassificationStore(_databasePath);
        var result = reopened.GetOrSuggest("Roboto");

        Assert.Equal(FontCategory.SansSerif, result.MainCategory);
        Assert.True(result.IsMainCategoryManual);
    }

    /// <summary>
    /// Regressietest voor §12.12: het handmatig zetten van de hoofdcategorie mag een nog niet
    /// bevestigde licentie-suggestie niet "bevriezen" op de placeholder-waarde (Unknown) die
    /// destijds — bij het schrijven van die ene Upsert-aanroep — werd opgeslagen. Een latere
    /// GetOrSuggest-aanroep mét een licentie-heuristiek moet nog altijd een vers voorstel geven.
    /// </summary>
    [Fact]
    public void SetMainCategory_DoesNotFreezeLicenseTypeSuggestion()
    {
        _store.SetMainCategory("Some Free Font", FontCategory.SansSerif);

        var result = _store.GetOrSuggest("Some Free Font", () => FontLicenseType.FreeCommercial);

        Assert.Equal(FontLicenseType.FreeCommercial, result.LicenseType);
        Assert.False(result.IsLicenseTypeManual);
    }

    [Fact]
    public void GetOrSuggest_DoesNotInvokeLicenseSuggestion_WhenLicenseTypeAlreadyManual()
    {
        _store.SetLicenseType("Some Paid Font", FontLicenseType.CommercialPaid);

        var invoked = false;
        var result = _store.GetOrSuggest("Some Paid Font", () =>
        {
            invoked = true;
            return FontLicenseType.FreeCommercial;
        });

        Assert.False(invoked);
        Assert.Equal(FontLicenseType.CommercialPaid, result.LicenseType);
    }
}
