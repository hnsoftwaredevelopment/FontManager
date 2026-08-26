using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using FontManager.Core.Models;
using FontManager.Core.Services;

namespace FontManager.App.ViewModels;

/// <summary>
/// UI-vriendelijke wrapper rond <see cref="InstalledFontFamily"/>: groepeert alle faces van
/// dezelfde familie en levert een kant-en-klare WPF <see cref="FontFamily"/> voor previews.
/// </summary>
public sealed class FontFamilyViewModel : ObservableObject
{
    private readonly FontClassificationStore _classificationStore;
    private readonly FontTagStore _tagStore;
    private readonly FontProjectStore _projectStore;
    private FontClassification _classification;

    public FontFamilyViewModel(
        InstalledFontFamily family,
        FontClassificationStore classificationStore,
        FontTagStore tagStore,
        FontProjectStore projectStore,
        IReadOnlyList<FontTag>? tags = null,
        IReadOnlyList<ProjectMembership>? projectMemberships = null)
    {
        Family = family;
        Faces = new ObservableCollection<FontFaceViewModel>(family.Faces.Select(f => new FontFaceViewModel(f)));
        _classificationStore = classificationStore;
        _tagStore = tagStore;
        _projectStore = projectStore;
        Tags = new ObservableCollection<FontTag>(tags ?? Array.Empty<FontTag>());
        Projects = new ObservableCollection<ProjectMembershipViewModel>(
            (projectMemberships ?? Array.Empty<ProjectMembership>())
                .Select(m => new ProjectMembershipViewModel(m.Project, m.Usages, family.FamilyName, projectStore)));

        // De licentie-suggestie (zie §12.12) vraagt om een GlyphTypeface van het fontbestand op te
        // bouwen — bewust pas gedaan via deze lazy Func, want FontClassificationStore.GetOrSuggest
        // roept hem alleen aan als het licentietype nog geen handmatige keuze is.
        _classification = classificationStore.GetOrSuggest(family.FamilyName, () => PrimaryFace.SuggestLicenseType());
    }

    /// <summary>
    /// Tags die de gebruiker aan deze familie heeft gekoppeld (zie §12.16). Bewust een losse
    /// <see cref="ObservableCollection{T}"/> die meteen wordt bijgewerkt door <see cref="AddTag"/>/
    /// <see cref="RemoveTag"/>, in plaats van te wachten op de volgende volledige herscan —
    /// zelfde reden als waarom classificatiewijzigingen direct in de UI zichtbaar zijn.
    /// </summary>
    public ObservableCollection<FontTag> Tags { get; }

    /// <summary>Koppelt <paramref name="tag"/> aan deze familie, in de database én meteen in de UI. Geen effect als de tag al gekoppeld is.</summary>
    public void AddTag(FontTag tag)
    {
        if (Tags.Any(t => t.Id == tag.Id))
        {
            return;
        }

        _tagStore.AddTagToFamily(FamilyName, tag.Id);
        Tags.Add(tag);
    }

    /// <summary>Ontkoppelt <paramref name="tag"/> van deze familie, in de database én meteen in de UI.</summary>
    public void RemoveTag(FontTag tag)
    {
        _tagStore.RemoveTagFromFamily(FamilyName, tag.Id);

        var existing = Tags.FirstOrDefault(t => t.Id == tag.Id);
        if (existing is not null)
        {
            Tags.Remove(existing);
        }
    }

    /// <summary>
    /// True als een van de tags van deze familie <paramref name="searchText"/> bevat — zie §7.4
    /// van het ontwerp ("een zoekbalk filtert direct op naam/tag/project"). Gebruikt door
    /// <c>MainViewModel.ApplyFilter</c> als aanvulling op de bestaande naam-zoekfilter.
    /// </summary>
    public bool MatchesTagSearch(string searchText) =>
        Tags.Any(t => t.Name.Contains(searchText, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>
    /// Projecten waaraan deze familie gekoppeld is, elk met de eigen gebruikslabels van díe
    /// koppeling (zie §12.18, tweede Fase 2-increment na tags). Zelfde opzet als <see cref="Tags"/>:
    /// direct bijgewerkt door <see cref="AddProject"/>/<see cref="RemoveProject"/>, geen volledige
    /// herscan nodig.
    /// </summary>
    public ObservableCollection<ProjectMembershipViewModel> Projects { get; }

    /// <summary>Koppelt <paramref name="project"/> aan deze familie, in de database én meteen in de UI. Geen effect als de koppeling al bestaat.</summary>
    public void AddProject(Project project)
    {
        if (Projects.Any(p => p.Project.Id == project.Id))
        {
            return;
        }

        _projectStore.AddFamilyToProject(FamilyName, project.Id);
        Projects.Add(new ProjectMembershipViewModel(project, Array.Empty<string>(), FamilyName, _projectStore));
    }

    /// <summary>
    /// Ontkoppelt <paramref name="project"/> van deze familie, in de database én meteen in de UI.
    /// Anders dan bij tags blijft het project zelf altijd bestaan (zie <see cref="FontProjectStore"/>).
    /// </summary>
    public void RemoveProject(Project project)
    {
        _projectStore.RemoveFamilyFromProject(FamilyName, project.Id);

        var existing = Projects.FirstOrDefault(p => p.Project.Id == project.Id);
        if (existing is not null)
        {
            Projects.Remove(existing);
        }
    }

    /// <summary>True als deze familie aan een project hangt waarvan de naam <paramref name="searchText"/> bevat (zie §7.4 van het ontwerp).</summary>
    public bool MatchesProjectSearch(string searchText) =>
        Projects.Any(p => p.Name.Contains(searchText, StringComparison.CurrentCultureIgnoreCase));

    public InstalledFontFamily Family { get; }

    /// <summary>Hoofdcategorie (zie §6/§12.11): opgeslagen keuze, of anders een automatisch voorstel.</summary>
    public FontCategory MainCategory => _classification.MainCategory;

    /// <summary>True als de hoofdcategorie door de gebruiker zelf is ingesteld (geen voorstel meer).</summary>
    public bool IsMainCategoryManual => _classification.IsMainCategoryManual;

    /// <summary>True zolang de hoofdcategorie nog een automatisch voorstel is (nog niet door de gebruiker bevestigd/aangepast).</summary>
    public bool IsMainCategorySuggested => !IsMainCategoryManual;

    /// <summary>Resx-sleutel voor de vertaalde weergavenaam van <see cref="MainCategory"/>.</summary>
    public string MainCategoryLabelKey => FontCategoryDisplay.LabelKeyFor(MainCategory);

    /// <summary>Licentietype-subcategorie (zie §6/§12.11): uitsluitend handmatig in te stellen.</summary>
    public FontLicenseType LicenseType => _classification.LicenseType;

    public bool IsLicenseTypeManual => _classification.IsLicenseTypeManual;

    /// <summary>True zolang het licentietype nog een automatisch voorstel is (zie §12.12), nog niet door de gebruiker bevestigd/aangepast.</summary>
    public bool IsLicenseTypeSuggested => !IsLicenseTypeManual;

    /// <summary>Resx-sleutel voor de vertaalde weergavenaam van <see cref="LicenseType"/>.</summary>
    public string LicenseTypeLabelKey => FontCategoryDisplay.LabelKeyFor(LicenseType);

    /// <summary>Stelt de hoofdcategorie handmatig in — blijft daarna behouden bij een herscan (zie §12.11).</summary>
    public void SetMainCategory(FontCategory category)
    {
        _classificationStore.SetMainCategory(FamilyName, category);
        _classification = _classification with { MainCategory = category, IsMainCategoryManual = true };
        OnPropertyChanged(nameof(MainCategory));
        OnPropertyChanged(nameof(IsMainCategoryManual));
        OnPropertyChanged(nameof(IsMainCategorySuggested));
        OnPropertyChanged(nameof(MainCategoryLabelKey));
    }

    /// <summary>Stelt het licentietype handmatig in — blijft daarna behouden bij een herscan (zie §12.11).</summary>
    public void SetLicenseType(FontLicenseType licenseType)
    {
        _classificationStore.SetLicenseType(FamilyName, licenseType);
        _classification = _classification with { LicenseType = licenseType, IsLicenseTypeManual = true };
        OnPropertyChanged(nameof(LicenseType));
        OnPropertyChanged(nameof(IsLicenseTypeManual));
        OnPropertyChanged(nameof(IsLicenseTypeSuggested));
        OnPropertyChanged(nameof(LicenseTypeLabelKey));
    }

    public string FamilyName => Family.FamilyName;

    public bool IsInstalled => Family.IsInstalled;

    /// <summary>True als alle faces van deze familie geïnstalleerd zijn.</summary>
    public bool AllFacesInstalled => Faces.All(f => f.IsInstalled);

    /// <summary>True als geen enkele face van deze familie geïnstalleerd is (alleen op schijf gevonden).</summary>
    public bool NoFacesInstalled => Faces.All(f => f.IsNotInstalled);

    /// <summary>True als sommige, maar niet alle, faces van deze familie geïnstalleerd zijn.</summary>
    public bool IsPartiallyInstalled => !AllFacesInstalled && !NoFacesInstalled;

    /// <summary>
    /// True zodra minstens één face van deze familie nog niet geïnstalleerd is — bepaalt de
    /// zichtbaarheid van de "ontbrekende stijlen installeren"-knop (zie
    /// <c>MainViewModel.InstallMissingFacesForSelectedFamilyAsync</c>, 2026-08-19). Bewust op
    /// familieniveau in plaats van op de losse <c>SelectedFace</c>: die knop installeert nu alle
    /// nog ontbrekende stijlen tegelijk, dus moet ook zichtbaar blijven als toevallig net de al
    /// geïnstalleerde stijl geselecteerd is terwijl een andere stijl van dezelfde familie nog
    /// ontbreekt.
    /// </summary>
    public bool HasMissingFaces => !AllFacesInstalled;

    private bool _isCheckedForBulkInstall;

    /// <summary>
    /// True als de gebruiker deze familie heeft aangevinkt om mee te nemen in de
    /// "Geselecteerde fonts installeren"-actie (zie §12.27). Bewust een losse, pure UI-status,
    /// onafhankelijk van <c>MainViewModel.SelectedFamily</c> (dat blijft de klassieke "welke
    /// familie toont het detailpaneel"-selectie) — zo kun je meerdere families aanvinken voor
    /// bulkinstallatie terwijl het detailpaneel intussen een andere familie laat zien.
    /// <see cref="MainViewModel.RebuildFamilies"/> zet deze vlag na een herscan terug op de
    /// nieuwe familie-instanties (families worden daarbij opnieuw aangemaakt), zodat een
    /// lopende selectie niet ongemerkt verdwijnt als er toevallig net een achtergrondscan klaar
    /// komt.
    /// </summary>
    public bool IsCheckedForBulkInstall
    {
        get => _isCheckedForBulkInstall;
        set => SetProperty(ref _isCheckedForBulkInstall, value);
    }

    public ObservableCollection<FontFaceViewModel> Faces { get; }

    public FontFaceViewModel PrimaryFace =>
        Faces.FirstOrDefault(f => f.WeightLabel == "Regular" && !f.IsItalic) ?? Faces[0];

    // Voor de familietegel in de lijst gebruiken we de preview-logica van de "primaire" face:
    // die kiest zelf tussen de systeem-familienaam (geïnstalleerd) en de "private font"-URI
    // vanaf schijf (nog niet geïnstalleerd) — zie FontFaceViewModel.PreviewFontFamily.
    public FontFamily PreviewFontFamily => PrimaryFace.PreviewFontFamily;

    public string FaceSummary => string.Join(", ", Faces.Select(f => f.FaceName).Distinct());
}
