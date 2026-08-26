using System.IO;
using FontManager.Core.Services;
using Xunit;

namespace FontManager.Tests;

/// <summary>
/// Elke test gebruikt een eigen tijdelijk SQLite-bestand, zodat tests elkaar niet kunnen
/// beïnvloeden en er niets achterblijft op de echte %AppData%-locatie — zelfde patroon als
/// <see cref="FontClassificationStoreTests"/>.
/// </summary>
public class FontTagStoreTests : IDisposable
{
    private readonly string _databasePath;
    private readonly FontTagStore _store;

    public FontTagStoreTests()
    {
        _databasePath = Path.Combine(Path.GetTempPath(), $"fontmanager-tags-tests-{Guid.NewGuid():N}.db");
        _store = new FontTagStore(_databasePath);
    }

    public void Dispose()
    {
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }
    }

    [Fact]
    public void GetOrCreateTag_CreatesNewTag_WhenNameDoesNotExistYet()
    {
        var tag = _store.GetOrCreateTag("Huisstijl");

        Assert.Equal("Huisstijl", tag.Name);
        Assert.True(tag.Id > 0);
        Assert.Null(tag.ColorHex);
    }

    [Fact]
    public void GetOrCreateTag_ReturnsExistingTag_WhenCalledAgainWithSameName()
    {
        var first = _store.GetOrCreateTag("Klant X");
        var second = _store.GetOrCreateTag("Klant X");

        Assert.Equal(first.Id, second.Id);
        Assert.Single(_store.GetAllTags());
    }

    [Fact]
    public void GetOrCreateTag_IsCaseInsensitive()
    {
        var first = _store.GetOrCreateTag("Website");
        var second = _store.GetOrCreateTag("WEBSITE");

        Assert.Equal(first.Id, second.Id);
        Assert.Single(_store.GetAllTags());
    }

    [Fact]
    public void GetOrCreateTag_ThrowsForEmptyName()
    {
        Assert.Throws<ArgumentException>(() => _store.GetOrCreateTag("   "));
    }

    [Fact]
    public void AddTagToFamily_MakesTagAppearInGetTagsByFamily()
    {
        var tag = _store.GetOrCreateTag("Huisstijl", "#4F8EF7");
        _store.AddTagToFamily("Roboto", tag.Id);

        var byFamily = _store.GetTagsByFamily();

        Assert.True(byFamily.ContainsKey("Roboto"));
        Assert.Single(byFamily["Roboto"]);
        Assert.Equal("Huisstijl", byFamily["Roboto"][0].Name);
        Assert.Equal("#4F8EF7", byFamily["Roboto"][0].ColorHex);
    }

    [Fact]
    public void GetTagsByFamily_KeyLookupIsCaseInsensitive()
    {
        var tag = _store.GetOrCreateTag("Huisstijl");
        _store.AddTagToFamily("Roboto", tag.Id);

        var byFamily = _store.GetTagsByFamily();

        Assert.True(byFamily.ContainsKey("ROBOTO"));
        Assert.True(byFamily.ContainsKey("roboto"));
    }

    [Fact]
    public void AddTagToFamily_IsIdempotent_WhenCalledTwice()
    {
        var tag = _store.GetOrCreateTag("Huisstijl");
        _store.AddTagToFamily("Roboto", tag.Id);
        _store.AddTagToFamily("Roboto", tag.Id);

        var byFamily = _store.GetTagsByFamily();

        Assert.Single(byFamily["Roboto"]);
    }

    [Fact]
    public void RemoveTagFromFamily_RemovesOnlyThatFamilysCoupling()
    {
        var tag = _store.GetOrCreateTag("Huisstijl");
        _store.AddTagToFamily("Roboto", tag.Id);
        _store.AddTagToFamily("Open Sans", tag.Id);

        _store.RemoveTagFromFamily("Roboto", tag.Id);

        var byFamily = _store.GetTagsByFamily();

        Assert.False(byFamily.ContainsKey("Roboto"));
        Assert.True(byFamily.ContainsKey("Open Sans"));
    }

    /// <summary>
    /// Regressietest voor Herberts feedback op 2026-08-19: hij verwijderde een tag van het enige
    /// font dat hem nog gebruikte en verwachtte dat de tag daarna ook niet meer in de lijst met
    /// beschikbare tags zou staan.
    /// </summary>
    [Fact]
    public void RemoveTagFromFamily_DeletesTagFromCatalog_WhenItWasTheLastFamilyUsingIt()
    {
        var tag = _store.GetOrCreateTag("Huisstijl");
        _store.AddTagToFamily("Roboto", tag.Id);

        _store.RemoveTagFromFamily("Roboto", tag.Id);

        Assert.Empty(_store.GetAllTags());
    }

    [Fact]
    public void RemoveTagFromFamily_KeepsTagInCatalog_WhenOtherFamiliesStillUseIt()
    {
        var tag = _store.GetOrCreateTag("Huisstijl");
        _store.AddTagToFamily("Roboto", tag.Id);
        _store.AddTagToFamily("Open Sans", tag.Id);

        _store.RemoveTagFromFamily("Roboto", tag.Id);

        Assert.Single(_store.GetAllTags());
    }

    [Fact]
    public void DeleteTag_RemovesTagAndAllItsFamilyCouplings()
    {
        var tag = _store.GetOrCreateTag("Tijdelijk");
        _store.AddTagToFamily("Roboto", tag.Id);
        _store.AddTagToFamily("Open Sans", tag.Id);

        _store.DeleteTag(tag.Id);

        Assert.Empty(_store.GetAllTags());
        Assert.Empty(_store.GetTagsByFamily());
    }

    [Fact]
    public void SecondStoreInstance_ReadsPreviouslyPersistedTagsAndCouplings()
    {
        var tag = _store.GetOrCreateTag("Huisstijl");
        _store.AddTagToFamily("Roboto", tag.Id);

        var reopened = new FontTagStore(_databasePath);
        var byFamily = reopened.GetTagsByFamily();

        Assert.True(byFamily.ContainsKey("Roboto"));
        Assert.Equal("Huisstijl", byFamily["Roboto"][0].Name);
    }
}
