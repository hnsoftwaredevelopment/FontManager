using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FontManager.App.Localization;
using FontManager.App.Themes;
using FontManager.App.Views;
using FontManager.Core.Models;
using FontManager.Core.Services;
using FontManager.Core.Settings;
using Microsoft.Win32;

namespace FontManager.App.ViewModels;

/// <summary>
/// Hoofd-viewmodel: scant geïnstalleerde fonts, scant op de achtergrond gekoppelde mappen op
/// (nog) niet-geïnstalleerde fontbestanden, en verwerkt de commando's voor installeren,
/// verwijderen, mapbeheer, taalwissel en themawissel.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IFontScanService _scanService;
    private readonly IFontInstallService _installService;
    private readonly ISettingsService _settingsService;
    private readonly FontDriveIndexService _driveIndexService;
    private readonly FontDriveIndexCacheService _driveIndexCacheService;
    private readonly FontClassificationStore _classificationStore;
    private readonly FontTagStore _tagStore;
    private readonly FontProjectStore _projectStore;

    private List<FontFamilyViewModel> _allFamilies = new();

    // Laatst gescande geïnstalleerde fonts (vóór het samenvoegen met schijf-ontdekkingen).
    private List<InstalledFontFamily> _installedFamilies = new();

    // Op schijf gevonden, (nog) niet-geïnstalleerde fontbestanden, key = volledig bestandspad.
    private readonly Dictionary<string, FontFileMetadata> _discoveredFontFiles = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _diskScanCts;

    // Naam van de familie die na de volgende refresh geselecteerd moet worden
    // (gebruikt na installeren, zodat je direct ziet en kunt controleren dat het gelukt is).
    private string? _pendingSelection;

    public MainViewModel(
        IFontScanService scanService,
        IFontInstallService installService,
        ISettingsService settingsService,
        FontDriveIndexService driveIndexService,
        FontDriveIndexCacheService driveIndexCacheService,
        FontClassificationStore classificationStore,
        FontTagStore tagStore,
        FontProjectStore projectStore)
    {
        _scanService = scanService;
        _installService = installService;
        _settingsService = settingsService;
        _driveIndexService = driveIndexService;
        _driveIndexCacheService = driveIndexCacheService;
        _classificationStore = classificationStore;
        _tagStore = tagStore;
        _projectStore = projectStore;

        Families = new ObservableCollection<FontFamilyViewModel>();
        WatchedDirectories = new ObservableCollection<string>();
        AllTags = new ObservableCollection<FontTag>();
        AllProjects = new ObservableCollection<Project>();
    }

    public ObservableCollection<FontFamilyViewModel> Families { get; }

    /// <summary>Mappen die op de achtergrond worden gescand op (nog) niet-geïnstalleerde fontbestanden.</summary>
    public ObservableCollection<string> WatchedDirectories { get; }

    /// <summary>
    /// Alle bestaande tags (zie §12.16), voor de "bestaande tags"-suggestie bij het toevoegen van
    /// een tag aan een familie. Wordt na elke <see cref="RebuildFamilies"/> en na het aanmaken van
    /// een nieuwe tag ververst via <see cref="RefreshAllTags"/>.
    /// </summary>
    public ObservableCollection<FontTag> AllTags { get; private set; }

    /// <summary>
    /// Chips voor de tag-filterknoppen boven de fontlijst (zie §12.17). Aparte collectie van
    /// <see cref="AllTags"/> (in plaats van AllTags rechtstreeks in de UI te binden) omdat elke
    /// chip zijn eigen <see cref="TagChipViewModel.IsSelected"/> nodig heeft om zichzelf te
    /// highlighten zonder een converter in de XAML.
    /// </summary>
    public ObservableCollection<TagChipViewModel> TagFilterChips { get; } = new();

    /// <summary>Tagfilter boven de fontlijst (zie §12.17): <c>null</c> = alle tags.</summary>
    [ObservableProperty]
    private FontTag? _selectedTagFilter;

    public bool IsTagFilterAll => SelectedTagFilter is null;

    /// <summary>Tekst in het "nieuwe tag"-invoerveld van het detailpaneel.</summary>
    [ObservableProperty]
    private string _newTagText = string.Empty;

    /// <summary>
    /// Bestaande tags die overeenkomen met <see cref="NewTagText"/> en nog NIET aan de
    /// geselecteerde familie hangen — voorkomt dat Herbert per ongeluk een net iets anders
    /// gespelde dubbele tag aanmaakt (zie §12.17) doordat hij niet zag dat de tag al bestond.
    /// </summary>
    public IReadOnlyList<FontTag> TagSuggestions =>
        SelectedFamily is null || string.IsNullOrWhiteSpace(NewTagText)
            ? Array.Empty<FontTag>()
            : AllTags
                .Where(t => t.Name.Contains(NewTagText, StringComparison.CurrentCultureIgnoreCase))
                .Where(t => !SelectedFamily.Tags.Any(existing => existing.Id == t.Id))
                .Take(8)
                .ToList();

    public bool HasTagSuggestions => TagSuggestions.Count > 0;

    partial void OnNewTagTextChanged(string value)
    {
        OnPropertyChanged(nameof(TagSuggestions));
        OnPropertyChanged(nameof(HasTagSuggestions));
    }

    /// <summary>
    /// Of de Projecten-functie zichtbaar is (linkerpaneel-filter + detailpaneel) — zie §12.18/§12.23.
    /// Herbert gaf al bij het bouwen van Projecten aan dat dit voor een "normale" gebruiker overkill
    /// kan zijn; sinds §12.23 is dit een echte, opgeslagen instelling (in plaats van een hardcoded
    /// <c>true</c>), aan/uit te zetten via het projectbeheerscherm. Bewust een gewone property (geen
    /// <c>[ObservableProperty]</c>): de waarde leeft in <c>_settingsService.Current</c>, niet in een
    /// eigen backing field, dus <see cref="ObservableObject.OnPropertyChanged(string?)"/> wordt
    /// hier zelf expliciet aangeroepen.
    /// </summary>
    public bool IsProjectsFeatureEnabled
    {
        get => _settingsService.Current.ProjectsFeatureEnabled;
        set
        {
            if (_settingsService.Current.ProjectsFeatureEnabled == value)
            {
                return;
            }

            _settingsService.Current.ProjectsFeatureEnabled = value;
            OnPropertyChanged();
            _ = _settingsService.SaveAsync();
        }
    }

    /// <summary>
    /// Beschikbare thema's voor de combobox in het instellingenscherm (zie §12.24) — een vaste,
    /// niet-verversende lijst (de weergavenamen zelf verversen live via
    /// <see cref="Converters.LocalizedKeyMultiConverter"/> in de XAML, dus hier is geen
    /// <c>ObservableCollection</c> nodig).
    /// </summary>
    public IReadOnlyList<ThemeOptionViewModel> ThemeOptions { get; } = new List<ThemeOptionViewModel>
    {
        new("Light", "ThemeNameLight"),
        new("Dark", "ThemeNameDark"),
        new("LightBlue", "ThemeNameLightBlue"),
        new("DarkBlue", "ThemeNameDarkBlue"),
        new("DarkRed", "ThemeNameDarkRed"),
        new("DarkGreen", "ThemeNameDarkGreen"),
        new("Sepia", "ThemeNameSepia"),
    };

    /// <summary>
    /// Actief thema, tweeweg gebonden aan de combobox in het instellingenscherm (zie §12.24) —
    /// zelfde opzet als <see cref="IsProjectsFeatureEnabled"/>: de waarde leeft in
    /// <c>_settingsService.Current</c>, dus geen <c>[ObservableProperty]</c> maar een gewone
    /// property met een expliciete <c>OnPropertyChanged</c>-aanroep. Doet hetzelfde als
    /// <see cref="SetTheme"/> (dat commando blijft bestaan, maar wordt niet meer vanuit de UI
    /// aangeroepen sinds de knoppen zijn vervangen door deze combobox).
    /// </summary>
    public string SelectedTheme
    {
        get => _settingsService.Current.Theme;
        set
        {
            if (_settingsService.Current.Theme == value)
            {
                return;
            }

            ThemeManager.ApplyTheme(value);
            _settingsService.Current.Theme = value;
            OnPropertyChanged();
            _ = _settingsService.SaveAsync();
        }
    }

    /// <summary>
    /// Alle bestaande projecten (zie §12.18), voor de "bestaande projecten"-suggestie bij het
    /// koppelen van een project aan een familie — zelfde patroon als <see cref="AllTags"/>.
    /// </summary>
    public ObservableCollection<Project> AllProjects { get; private set; }

    /// <summary>Chips voor de project-filterknoppen boven de fontlijst (zie §12.18) — zelfde
    /// aanpak als <see cref="TagFilterChips"/>.</summary>
    public ObservableCollection<ProjectChipViewModel> ProjectFilterChips { get; } = new();

    /// <summary>Projectfilter boven de fontlijst (zie §12.18): <c>null</c> = alle projecten.</summary>
    [ObservableProperty]
    private Project? _selectedProjectFilter;

    public bool IsProjectFilterAll => SelectedProjectFilter is null;

    /// <summary>Tekst in het "nieuw project"-invoerveld van het detailpaneel.</summary>
    [ObservableProperty]
    private string _newProjectText = string.Empty;

    /// <summary>
    /// Bestaande projecten die overeenkomen met <see cref="NewProjectText"/> en waar de
    /// geselecteerde familie nog niet aan gekoppeld is — zelfde reden als <see cref="TagSuggestions"/>.
    /// </summary>
    public IReadOnlyList<Project> ProjectSuggestions =>
        SelectedFamily is null || string.IsNullOrWhiteSpace(NewProjectText)
            ? Array.Empty<Project>()
            : AllProjects
                .Where(p => p.Name.Contains(NewProjectText, StringComparison.CurrentCultureIgnoreCase))
                .Where(p => !SelectedFamily.Projects.Any(existing => existing.Project.Id == p.Id))
                .Take(8)
                .ToList();

    public bool HasProjectSuggestions => ProjectSuggestions.Count > 0;

    partial void OnNewProjectTextChanged(string value)
    {
        OnPropertyChanged(nameof(ProjectSuggestions));
        OnPropertyChanged(nameof(HasProjectSuggestions));
    }

    [ObservableProperty]
    private FontFamilyViewModel? _selectedFamily;

    [ObservableProperty]
    private FontFaceViewModel? _selectedFace;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private string _customPreviewText = string.Empty;

    [ObservableProperty]
    private double _previewFontSize = 28;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private bool _isScanningDisk;

    [ObservableProperty]
    private string _diskScanStatusMessage = string.Empty;

    // Filter boven de fontlijst: alles / alleen geïnstalleerd / alleen niet-geïnstalleerd.
    // Een familie telt als "geïnstalleerd" zodra minstens één face geïnstalleerd is, en als
    // "niet geïnstalleerd" zodra minstens één face dat nog niet is — zo blijft een deels
    // geïnstalleerde familie (bijv. alleen Regular, nog geen Bold) in beide filters zichtbaar.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterInstalledOnly), nameof(IsFilterNotInstalledOnly))]
    private FontStatusFilter _selectedStatusFilter = FontStatusFilter.All;

    public bool IsFilterAll => SelectedStatusFilter == FontStatusFilter.All;

    public bool IsFilterInstalledOnly => SelectedStatusFilter == FontStatusFilter.InstalledOnly;

    public bool IsFilterNotInstalledOnly => SelectedStatusFilter == FontStatusFilter.NotInstalledOnly;

    // Aantallen voor de drie statusfilter-knoppen (zie §12.12 — zelfde aanpak als de
    // categorie-aantallen): ook hier bewust over de volledige familielijst, onafhankelijk van het
    // huidige categorie-/zoekfilter, zodat de aantallen niet verspringen zodra je een ander filter
    // kiest.
    [ObservableProperty]
    private int _allStatusCount;

    [ObservableProperty]
    private int _installedStatusCount;

    [ObservableProperty]
    private int _notInstalledStatusCount;

    /// <summary>Categoriefilter boven de fontlijst (zie §12.11): null = alle categorieën, anders
    /// alleen families waarvan de (opgeslagen of voorgestelde) hoofdcategorie overeenkomt.</summary>
    [ObservableProperty]
    private FontCategory? _selectedCategoryFilter;

    public bool IsCategoryFilterAll => SelectedCategoryFilter is null;

    // Aantallen per categorie voor de filter-chips boven de fontlijst (zie §12.12), bv.
    // "Sans Serif (128)". Bewust berekend over de VOLLEDIGE familielijst (dus onafhankelijk van
    // het huidige status-/zoekfilter) zodat de aantallen niet door elkaar heen veranderen zodra je
    // zelf een ander filter kiest — en zodat een categorie-knop niet zijn eigen aantal beïnvloedt
    // door hem te selecteren. Individuele properties per categorie (in plaats van één dictionary)
    // sluiten aan bij het bestaande patroon van IsFilterAll/IsCategoryFilterAll: eenvoudige,
    // rechtstreekse XAML-bindingen zonder converter.
    [ObservableProperty]
    private int _allCategoryCount;

    [ObservableProperty]
    private int _serifCategoryCount;

    [ObservableProperty]
    private int _sansSerifCategoryCount;

    [ObservableProperty]
    private int _scriptCategoryCount;

    [ObservableProperty]
    private int _displayCategoryCount;

    [ObservableProperty]
    private int _slabSerifCategoryCount;

    [ObservableProperty]
    private int _monospaceCategoryCount;

    [ObservableProperty]
    private int _blackletterCategoryCount;

    [ObservableProperty]
    private int _symbolCategoryCount;

    [ObservableProperty]
    private int _unclassifiedCategoryCount;

    /// <summary>Herberekent zowel de statusfilter- als de categoriefilter-aantallen (zie §12.12)
    /// in één keer — beide zijn afgeleid van dezelfde volledige familielijst.</summary>
    private void RecalculateFilterCounts()
    {
        AllStatusCount = _allFamilies.Count;
        InstalledStatusCount = _allFamilies.Count(f => !f.NoFacesInstalled);
        NotInstalledStatusCount = _allFamilies.Count(f => !f.AllFacesInstalled);

        var counts = _allFamilies
            .GroupBy(f => f.MainCategory)
            .ToDictionary(g => g.Key, g => g.Count());

        AllCategoryCount = _allFamilies.Count;
        SerifCategoryCount = counts.GetValueOrDefault(FontCategory.Serif);
        SansSerifCategoryCount = counts.GetValueOrDefault(FontCategory.SansSerif);
        ScriptCategoryCount = counts.GetValueOrDefault(FontCategory.Script);
        DisplayCategoryCount = counts.GetValueOrDefault(FontCategory.Display);
        SlabSerifCategoryCount = counts.GetValueOrDefault(FontCategory.SlabSerif);
        MonospaceCategoryCount = counts.GetValueOrDefault(FontCategory.Monospace);
        BlackletterCategoryCount = counts.GetValueOrDefault(FontCategory.Blackletter);
        SymbolCategoryCount = counts.GetValueOrDefault(FontCategory.Symbol);
        UnclassifiedCategoryCount = counts.GetValueOrDefault(FontCategory.Unclassified);
    }

    /// <summary>
    /// Laadt de instellingen en past taal/thema toe. Bewust een aparte, EERSTE initialisatiefase
    /// die <c>App.xaml.cs</c> aanroept VÓÓRDAT het hoofdvenster wordt getoond (zie §12.21) — zonder
    /// deze scheiding werd het venster al zichtbaar (en begon WPF al met de eerste render-/
    /// bindingpas, óók voor pas later dynamisch opgebouwde content zoals de projectkaarten)
    /// terwijl de opgeslagen taal nog niet was toegepast. Herbert zag daardoor bij het opstarten
    /// van de app de teksten binnen elke projectkaart in de systeemstandaardtaal staan in plaats
    /// van de opgeslagen taal, totdat hij zelf een keer de taal wisselde (wat alle op dat moment
    /// bestaande <c>{loc:Loc}</c>-bindingen in de hele visuele boom geforceerd laat verversen).
    /// </summary>
    public async Task LoadSettingsAndApplyLanguageAndThemeAsync()
    {
        await _settingsService.LoadAsync();
        LocalizationManager.Instance.SetLanguage(_settingsService.Current.Language);
        ThemeManager.ApplyTheme(_settingsService.Current.Theme);
    }

    /// <summary>
    /// Tweede initialisatiefase: gaat ervan uit dat <see cref="LoadSettingsAndApplyLanguageAndThemeAsync"/>
    /// al is aangeroepen. Vult de gekoppelde mappen, scant de geïnstalleerde fonts en start
    /// daarna de achtergrondscan van die mappen. Wordt aangeroepen NADAT het hoofdvenster al
    /// zichtbaar is (zie §12.21) — dit deel mag best wat langer duren (fontscans, database-
    /// queries) zonder de eerste render van het venster te vertragen.
    /// </summary>
    public async Task InitializeAsync()
    {
        await EnsureDefaultWatchedDirectoriesAsync();
        await EnsureCloudFontsWatchedDirectoryAsync();

        WatchedDirectories.Clear();
        foreach (var directory in _settingsService.Current.WatchedDirectories)
        {
            WatchedDirectories.Add(directory);
        }

        await RefreshAsync();

        // Bewust niet awaiten: de schijfscan mag op de achtergrond doorlopen terwijl de
        // gebruiker de al-geïnstalleerde fonts bekijkt.
        _ = ScanWatchedDirectoriesAsync();
    }

    /// <summary>
    /// Vult bij eerste gebruik (nog geen gekoppelde mappen) een bescheiden standaardset in met de
    /// mappen waar fontbestanden in de praktijk het vaakst belanden:
    /// - Downloads: waar een gedownload fontbestand rechtstreeks terechtkomt.
    /// - Bureaublad: vaak een tijdelijke "neerzetplek" voor bestanden.
    /// - Documenten\Fonts: een veelgebruikte handmatige conventie bij ontwerpers/typografen om
    ///   fonts te verzamelen vóór installatie — alleen toegevoegd als die map al bestaat, we maken
    ///   hem niet zelf aan.
    /// Bewust NIET de hele Documenten-map (kan met OneDrive-synchronisatie en projectarchieven al
    /// snel enorm en traag zijn) en géén volledige schijfscan als default — dat zou de opstart
    /// onvoorspelbaar traag maken. De gebruiker kan zelf extra mappen (of een hele schijf)
    /// toevoegen via "Map toevoegen…", en elke gekoppelde map ook weer verwijderen met het
    /// ✕-icoon in de chip-lijst.
    /// </summary>
    private async Task EnsureDefaultWatchedDirectoriesAsync()
    {
        if (_settingsService.Current.WatchedDirectories.Count > 0)
        {
            return;
        }

        // Volledig gekwalificeerd (System.IO.Path/Directory) om botsing te vermijden met
        // System.Windows.Shapes.Path, dat via WPF's implicit usings ook "Path" in scope brengt.
        var documentsFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        var candidates = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            System.IO.Path.Combine(documentsFolder, "Fonts")
        };

        var added = false;

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && System.IO.Directory.Exists(candidate))
            {
                _settingsService.Current.WatchedDirectories.Add(candidate);
                added = true;
            }
        }

        if (added)
        {
            await _settingsService.SaveAsync();
        }
    }

    /// <summary>
    /// Zorgt ervoor dat de Microsoft 365 "cloud fonts"-cache als gekoppelde map aanwezig is (zie
    /// §12.26) — bij ELKE opstart gecontroleerd, niet alleen bij een compleet lege mappenlijst
    /// zoals <see cref="EnsureDefaultWatchedDirectoriesAsync"/>. Reden: Herbert (en straks
    /// mogelijk andere gebruikers) had al eigen mappen gekoppeld toen deze feature werd
    /// toegevoegd, dus de "alleen bij eerste gebruik"-aanpak zou deze map nooit hebben bereikt
    /// voor een bestaande installatie. Microsoft 365-apps (Word, Excel, ...) downloaden bepaalde
    /// fonts (bv. Aptos, het huidige standaard-Office-lettertype) bewust NIET als normaal
    /// systeemfont, maar cachen ze hier — onbereikbaar voor het Configuratiescherm én voor
    /// FontManager's normale scan (systeemfontcollectie + registry). Door deze map standaard mee
    /// te scannen, zijn zulke cloud fonts in elk geval zichtbaar in het overzicht (als "niet
    /// geïnstalleerd", want ze staan niet in de Windows-registry) — echt systeembreed
    /// installeren blijft een bewuste handeling van de gebruiker. Idempotent: doet niets als de
    /// map al gekoppeld is of niet bestaat (bv. omdat Office nog geen cloud fonts heeft
    /// gedownload, of niet geïnstalleerd is).
    /// </summary>
    private async Task EnsureCloudFontsWatchedDirectoryAsync()
    {
        var localAppDataFolder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var cloudFontsFolder = FontFileScanner.NormalizeFolderPath(
            System.IO.Path.Combine(localAppDataFolder, "Microsoft", "FontCache", "4", "CloudFonts"));

        if (!System.IO.Directory.Exists(cloudFontsFolder))
        {
            return;
        }

        var alreadyWatched = _settingsService.Current.WatchedDirectories.Any(
            directory => string.Equals(FontFileScanner.NormalizeFolderPath(directory), cloudFontsFolder, StringComparison.OrdinalIgnoreCase));

        if (alreadyWatched)
        {
            return;
        }

        _settingsService.Current.WatchedDirectories.Add(cloudFontsFolder);
        await _settingsService.SaveAsync();
    }

    partial void OnSelectedFamilyChanged(FontFamilyViewModel? value)
    {
        SelectedFace = value?.PrimaryFace;

        // De tag-/project-suggestielijsten hangen af van wat de geselecteerde familie al heeft.
        OnPropertyChanged(nameof(TagSuggestions));
        OnPropertyChanged(nameof(HasTagSuggestions));
        OnPropertyChanged(nameof(ProjectSuggestions));
        OnPropertyChanged(nameof(HasProjectSuggestions));

        // Ververs meteen de "staat al in de projectmap"-indicator (zie §12.20) voor het net
        // geselecteerde font — anders zou die pas bijwerken na de eerstvolgende kopieer-/
        // mapactie, en niet meteen bij het bekijken van een ander (al gekoppeld) font.
        RefreshProjectDirectoryPresence();
    }

    partial void OnSelectedTagFilterChanged(FontTag? value)
    {
        OnPropertyChanged(nameof(IsTagFilterAll));

        foreach (var chip in TagFilterChips)
        {
            chip.IsSelected = value is not null && chip.Tag.Id == value.Id;
        }

        ApplyFilter();
    }

    partial void OnSelectedProjectFilterChanged(Project? value)
    {
        OnPropertyChanged(nameof(IsProjectFilterAll));

        foreach (var chip in ProjectFilterChips)
        {
            chip.IsSelected = value is not null && chip.Project.Id == value.Id;
        }

        ApplyFilter();
    }

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
    }

    partial void OnSelectedStatusFilterChanged(FontStatusFilter value)
    {
        ApplyFilter();
    }

    partial void OnSelectedCategoryFilterChanged(FontCategory? value)
    {
        OnPropertyChanged(nameof(IsCategoryFilterAll));
        ApplyFilter();
    }

    /// <summary>Wisselt het statusfilter boven de fontlijst (alles / alleen geïnstalleerd / alleen niet-geïnstalleerd).</summary>
    [RelayCommand]
    private void SetStatusFilter(FontStatusFilter filter)
    {
        SelectedStatusFilter = filter;
    }

    /// <summary>Wisselt het categoriefilter boven de fontlijst (zie §12.11). <c>null</c> = alle categorieën.</summary>
    [RelayCommand]
    private void SetCategoryFilter(FontCategory? category)
    {
        SelectedCategoryFilter = category;
    }

    /// <summary>Wisselt het tagfilter boven de fontlijst (zie §12.17). <c>null</c> = alle tags.</summary>
    [RelayCommand]
    private void SetTagFilter(FontTag? tag)
    {
        SelectedTagFilter = tag;
    }

    /// <summary>Wisselt het projectfilter boven de fontlijst (zie §12.18). <c>null</c> = alle projecten.</summary>
    [RelayCommand]
    private void SetProjectFilter(Project? project)
    {
        SelectedProjectFilter = project;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        ErrorMessage = string.Empty;

        try
        {
            var families = await _scanService.ScanInstalledFontsAsync();
            _installedFamilies = families.ToList();
            RebuildFamilies();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Voegt de laatst gescande geïnstalleerde fonts en de op schijf ontdekte (nog) niet-geïnstalleerde
    /// fontbestanden samen tot één familie-lijst. Een schijf-ontdekking wordt genegeerd als er al een
    /// geïnstalleerde face met dezelfde (familie, face)-combinatie bestaat, zodat een download die
    /// toevallig nog in een gekoppelde map staat niet als "niet geïnstalleerd" dupliceert.
    /// </summary>
    private void RebuildFamilies()
    {
        var facesByFamily = new Dictionary<string, List<InstalledFontFace>>(StringComparer.OrdinalIgnoreCase);

        foreach (var family in _installedFamilies)
        {
            if (!facesByFamily.TryGetValue(family.FamilyName, out var list))
            {
                list = new List<InstalledFontFace>();
                facesByFamily[family.FamilyName] = list;
            }

            list.AddRange(family.Faces);
        }

        // Bestanden die niet meer op schijf staan (bv. handmatig verwijderd door de gebruiker,
        // of een verlopen scan-cache-vermelding van vóór de laatste rescan) mogen nooit als
        // "niet geïnstalleerd" font getoond worden. Anders blijft de app bij elke muisbeweging
        // over zo'n lijstitem proberen het inmiddels verdwenen bestand te renderen, wat telkens
        // dezelfde foutmelding laat terugkomen zodra je hem wegklikt — zie §12.10. Ruim stale
        // vermeldingen hier meteen op, zodat ze ook bij een volgende RebuildFamilies niet
        // terugkeren.
        var staleDiscoveredKeys = _discoveredFontFiles.Keys
            .Where(path => !System.IO.File.Exists(path))
            .ToList();

        foreach (var staleKey in staleDiscoveredKeys)
        {
            _discoveredFontFiles.Remove(staleKey);
        }

        // BELANGRIJK — §12.29, correctie op §12.28: hieronder werd ooit geprobeerd een schijf-
        // ontdekking als "inmiddels geïnstalleerd" te herkennen door het BESTANDSPAD te vergelijken
        // met het bestandspad van geïnstalleerde faces. Dat werkt structureel niet: een schijf-
        // ontdekking staat in de map van de gebruiker (bv. een OneDrive/Downloads-map), terwijl een
        // geïnstalleerd font staat in %LOCALAPPDATA%\Microsoft\Windows\Fonts of %WINDIR%\Fonts — twee
        // compleet verschillende paden voor hetzelfde font. Die vergelijking matchte daardoor vrijwel
        // nooit, met als gevolg dat een net geïnstalleerd font voor altijd in _discoveredFontFiles
        // bleef staan: de tellers werkten niet meer bij na een bulkinstallatie, en een hernieuwde
        // installatiepoging liep steeds vast op hetzelfde, al bij Windows geregistreerde doelbestand
        // ("wordt gebruikt door een ander proces"). Teruggezet naar de oorspronkelijke, bewezen
        // aanpak: matchen op familienaam + stijlnaam (zoals WPF die zelf rapporteert), niet op pad.
        var notInstalledCount = 0;
        var confirmedInstalledDiscoveredPaths = new List<string>();

        // Zie §12.30: familie+stijl-matching hierboven veronderstelt dat WPF de familienaam van
        // het al-geïnstalleerde bestand correct kan lezen (via Fonts.SystemFontFamilies). Voor een
        // deel van Herberts Microsoft 365-"cloud fonts" (§12.26, bv. de "Abadi"-familie) bleek dat
        // niet zo te zijn: diezelfde WPF-route die faalde bij installatie (zie de toelichting bij
        // FontInstallService.ReadFontNames) faalt kennelijk óók bij het herscannen, waardoor zo'n
        // font nooit via familie+stijl te matchen is — met als gevolg dat de app het bleef aanbieden
        // voor installatie, wat telkens vastliep op het al bij Windows geregistreerde doelbestand
        // ("wordt gebruikt door een ander proces"). Als extra, van naamherkenning onafhankelijk
        // vangnet: reken uit waar FontInstallService dit bestand daadwerkelijk naartoe zou kopiëren
        // (dezelfde bestandsnaam, in de vaste per-gebruiker Fonts-map) en kijk of daar al een bestand
        // staat — zo ja, dan is een installatiepoging sowieso zinloos (en potentieel schadelijk) en
        // behandelen we deze schijf-ontdekking ook als "klaar", ongeacht of de naam matcht.
        var perUserFontsFolder = FontInstallService.GetPerUserFontsFolder();

        foreach (var (filePath, metadata) in _discoveredFontFiles)
        {
            if (!facesByFamily.TryGetValue(metadata.FamilyName, out var list))
            {
                list = new List<InstalledFontFace>();
                facesByFamily[metadata.FamilyName] = list;
            }

            var alreadyInstalled = list.Any(f =>
                f.IsInstalled && string.Equals(f.FaceName, metadata.FaceName, StringComparison.OrdinalIgnoreCase));

            if (!alreadyInstalled)
            {
                var wouldBeTargetPath = System.IO.Path.Combine(perUserFontsFolder, System.IO.Path.GetFileName(filePath));
                if (!string.Equals(wouldBeTargetPath, filePath, StringComparison.OrdinalIgnoreCase) &&
                    System.IO.File.Exists(wouldBeTargetPath))
                {
                    alreadyInstalled = true;
                }
            }

            if (alreadyInstalled)
            {
                // Deze schijf-ontdekking is bij déze herscan daadwerkelijk als geïnstalleerd
                // teruggevonden (zelfde familie + stijl) — ruim het bestand nu blijvend op uit
                // _discoveredFontFiles, in plaats van het bij elke herscan opnieuw als "niet
                // geïnstalleerd" te blijven tonen en steeds opnieuw aan te bieden voor installatie.
                confirmedInstalledDiscoveredPaths.Add(filePath);
                continue;
            }

            list.Add(new InstalledFontFace
            {
                FamilyName = metadata.FamilyName,
                FaceName = metadata.FaceName,
                Weight = metadata.Weight,
                WeightLabel = metadata.WeightLabel,
                IsItalic = metadata.IsItalic,
                StretchLabel = metadata.StretchLabel,
                FilePath = filePath,
                FileFormat = metadata.FileFormat,
                Scope = FontInstallScope.NotInstalled
            });

            notInstalledCount++;
        }

        foreach (var confirmedPath in confirmedInstalledDiscoveredPaths)
        {
            _discoveredFontFiles.Remove(confirmedPath);
        }

        var preferredSelection = _pendingSelection ?? SelectedFamily?.FamilyName;

        // Eén query voor de tags/projecten van ALLE families in plaats van één query per familie
        // (zie FontTagStore.GetTagsByFamily / FontProjectStore.GetProjectsByFamily) — anders zou
        // het opbouwen van de fontlijst honderden losse database-roundtrips kosten.
        var tagsByFamily = _tagStore.GetTagsByFamily();
        var projectsByFamily = _projectStore.GetProjectsByFamily();

        // Bewaar welke families al aangevinkt waren voor "Geselecteerde fonts installeren" (zie
        // §12.27), want hieronder worden alle FontFamilyViewModel-instanties opnieuw aangemaakt —
        // zonder dit zou een lopende (achtergrond-)herscan een gebruiker die net een paar fonts
        // had aangevinkt, gewoon weer helemaal terug op nul zetten.
        var previouslyCheckedFamilyNames = _allFamilies
            .Where(f => f.IsCheckedForBulkInstall)
            .Select(f => f.FamilyName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _allFamilies = facesByFamily
            .Select(kvp => new FontFamilyViewModel(
                new InstalledFontFamily
                {
                    FamilyName = kvp.Key,
                    Faces = kvp.Value,
                    IsInstalled = kvp.Value.Any(f => f.IsInstalled)
                },
                _classificationStore,
                _tagStore,
                _projectStore,
                tagsByFamily.TryGetValue(kvp.Key, out var tags) ? tags : null,
                projectsByFamily.TryGetValue(kvp.Key, out var projects) ? projects : null))
            .OrderBy(f => f.FamilyName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        foreach (var family in _allFamilies)
        {
            // Alleen herstellen als er nog iets te installeren is — een familie die inmiddels
            // (bv. door een andere weg) volledig geïnstalleerd is, hoort niet meer aangevinkt te
            // blijven staan.
            if (family.HasMissingFaces && previouslyCheckedFamilyNames.Contains(family.FamilyName))
            {
                family.IsCheckedForBulkInstall = true;
            }
        }

        RecalculateFilterCounts();
        RefreshAllTags();
        RefreshAllProjects();
        ApplyFilter(preferredSelection);

        StatusMessage = string.Format(LocalizationManager.Instance["StatusBarCount"], _allFamilies.Count);

        DiskScanStatusMessage = notInstalledCount > 0
            ? string.Format(LocalizationManager.Instance["StatusScanFoundCount"], notInstalledCount)
            : string.Empty;
    }

    private void ApplyFilter() => ApplyFilter(_pendingSelection ?? SelectedFamily?.FamilyName);

    private void ApplyFilter(string? preferredSelection)
    {
        _pendingSelection = null;

        Families.Clear();

        IEnumerable<FontFamilyViewModel> query = _allFamilies;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            // Zoekt op familienaam, tag (zie §7.4 van het ontwerp en §12.16) én projectnaam (zie
            // §12.18) — zo vind je bv. alle fonts van het project "FontManager" door die naam in
            // te typen, ook als geen enkele familienaam die tekst bevat.
            query = query.Where(f =>
                f.FamilyName.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ||
                f.MatchesTagSearch(SearchText) ||
                f.MatchesProjectSearch(SearchText));
        }

        // "Alleen geïnstalleerd" toont elke familie met minstens één geïnstalleerde face;
        // "Alleen niet geïnstalleerd" toont elke familie met minstens één ontbrekende face.
        // Een deels geïnstalleerde familie voldoet dus aan beide filters — bewust, zodat je in
        // "niet geïnstalleerd" ook ziet welke fonts nog een ontbrekende face hebben, en in
        // "geïnstalleerd" niets kwijtraakt van wat al werkt.
        query = SelectedStatusFilter switch
        {
            FontStatusFilter.InstalledOnly => query.Where(f => !f.NoFacesInstalled),
            FontStatusFilter.NotInstalledOnly => query.Where(f => !f.AllFacesInstalled),
            _ => query
        };

        if (SelectedCategoryFilter is { } category)
        {
            query = query.Where(f => f.MainCategory == category);
        }

        if (SelectedTagFilter is { } tagFilter)
        {
            query = query.Where(f => f.Tags.Any(t => t.Id == tagFilter.Id));
        }

        if (SelectedProjectFilter is { } projectFilter)
        {
            query = query.Where(f => f.Projects.Any(p => p.Project.Id == projectFilter.Id));
        }

        foreach (var family in query)
        {
            Families.Add(family);
        }

        SelectedFamily = Families.FirstOrDefault(f => f.FamilyName == preferredSelection) ?? Families.FirstOrDefault();
    }

    [RelayCommand]
    private async Task InstallFontAsync()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Fontbestanden (*.ttf;*.otf)|*.ttf;*.otf",
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        await InstallFileAsync(dialog.FileName);
    }

    /// <summary>
    /// Installeert in één keer ALLE nog niet-geïnstalleerde faces (stijlen) van de geselecteerde
    /// familie. Vóór 2026-08-19 installeerde deze actie alleen de op dat moment geselecteerde face
    /// (<c>SelectedFace</c>, altijd de "primaire" face van de familie) — Herbert meldde dat een
    /// familie als "Bariol" (met losse bestanden voor Regular/Bold/Italic/etc.) daardoor bij
    /// "Niet geïnstalleerd" bleef staan nadat hij hem had geïnstalleerd: de overige stijlen van
    /// dezelfde familie stonden dan nog steeds als niet-geïnstalleerd op schijf, en één familie telt
    /// als "niet geïnstalleerd" zodra minstens één face dat nog is (zie <see cref="ApplyFilter()"/>).
    /// Faalt één stijl (bv. een vergrendeld bestand), dan gaat de installatie van de overige stijlen
    /// gewoon door — de gebruiker ziet daarna hoeveel stijlen gelukt zijn en welke niet.
    /// </summary>
    [RelayCommand]
    private async Task InstallMissingFacesForSelectedFamilyAsync()
    {
        var family = SelectedFamily;
        if (family is null)
        {
            return;
        }

        var facesToInstall = family.Faces
            .Where(f => f.IsNotInstalled && !string.IsNullOrEmpty(f.FilePath))
            .ToList();

        if (facesToInstall.Count == 0)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;
        _pendingSelection = family.FamilyName;

        var installedCount = 0;
        var failures = new List<string>();

        try
        {
            foreach (var face in facesToInstall)
            {
                try
                {
                    // Bewust NIET hier al uit _discoveredFontFiles verwijderen — zie de
                    // toelichting bij RebuildFamilies() (§12.28): WPF's interne fontcache pikt
                    // een zojuist geïnstalleerd font soms niet meteen op, en RebuildFamilies()
                    // ruimt het bestand nu pas op zodra de verse herscan hieronder het
                    // daadwerkelijk als geïnstalleerd bevestigt.
                    await _installService.InstallForCurrentUserAsync(face.FilePath!);
                    installedCount++;
                }
                catch (Exception ex)
                {
                    failures.Add(string.Format(
                        LocalizationManager.Instance["ErrorInstallFailedForStyle"], face.FaceName, ex.Message));
                }
            }

            // BELANGRIJK: eerst verversen, dan pas de foutmelding zetten — RefreshAsync() zet
            // ErrorMessage meteen bij de start terug op leeg, dus hiervóór zetten zou de melding
            // onmiddellijk weer laten verdwijnen zonder dat de gebruiker hem ooit ziet (gevonden
            // en gecorrigeerd bij het bouwen van InstallSelectedFamiliesAsync, zie §12.27).
            await RefreshAsync();

            if (failures.Count > 0)
            {
                var summary = string.Format(
                    LocalizationManager.Instance["ErrorInstallPartiallyFailed"], installedCount, facesToInstall.Count);
                ErrorMessage = summary + " " + string.Join(" ", failures);

                // Zie §12.29: naast de statusbalk (die alle mislukkingen bevat, maar bij veel
                // tegelijk lastig in één oogopslag te overzien is) ook wegschrijven naar een
                // logbestand, zodat het volledige overzicht altijd achteraf terug te vinden is.
                InstallErrorLogger.LogFailures(
                    $"Ontbrekende stijlen installeren — {family.FamilyName}", failures);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Installeert in één keer alle nog ontbrekende stijlen van ELKE familie die is aangevinkt
    /// met de nieuwe checkbox in de fontlijst (zie §12.27). Herbert vroeg hierom nadat hij had
    /// gemerkt dat "Ontbrekende stijlen installeren" alleen voor de op dat moment in het
    /// detailpaneel geselecteerde familie werkt — bij meerdere nieuwe fonts moest hij daardoor
    /// steeds een font selecteren, installeren, het volgende font selecteren, installeren, enz.
    /// Zelfde faalgedrag als <see cref="InstallMissingFacesForSelectedFamilyAsync"/>: als één
    /// stijl van één font mislukt (bv. een vergrendeld bestand), gaat de installatie van alle
    /// overige stijlen/fonts gewoon door — de gebruiker ziet daarna hoeveel stijlen in totaal
    /// gelukt zijn en welke niet.
    /// </summary>
    [RelayCommand]
    private async Task InstallSelectedFamiliesAsync()
    {
        var familiesToInstall = _allFamilies
            .Where(f => f.IsCheckedForBulkInstall && f.HasMissingFaces)
            .ToList();

        if (familiesToInstall.Count == 0)
        {
            ErrorMessage = LocalizationManager.Instance["ErrorNoFontsSelectedForBulkInstall"];
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;

        var installedFaceCount = 0;
        var attemptedFaceCount = 0;
        var failures = new List<string>();

        try
        {
            foreach (var family in familiesToInstall)
            {
                var facesToInstall = family.Faces
                    .Where(f => f.IsNotInstalled && !string.IsNullOrEmpty(f.FilePath))
                    .ToList();

                attemptedFaceCount += facesToInstall.Count;

                foreach (var face in facesToInstall)
                {
                    try
                    {
                        // Bewust NIET hier al uit _discoveredFontFiles verwijderen — zie de
                        // toelichting bij RebuildFamilies() (§12.28): WPF's interne fontcache
                        // pikt een zojuist geïnstalleerd font soms niet meteen op, en
                        // RebuildFamilies() ruimt het bestand nu pas op zodra de verse herscan
                        // hieronder het daadwerkelijk als geïnstalleerd bevestigt.
                        await _installService.InstallForCurrentUserAsync(face.FilePath!);
                        installedFaceCount++;
                    }
                    catch (Exception ex)
                    {
                        failures.Add(string.Format(
                            LocalizationManager.Instance["ErrorInstallFailedForFamilyStyle"],
                            family.FamilyName, face.FaceName, ex.Message));
                    }
                }
            }

            // BELANGRIJK: eerst verversen, dan pas het resultaat tonen — RefreshAsync() zet
            // ErrorMessage meteen bij de start terug op leeg (zie hierboven), dus als je die
            // hiervóór zou vullen, verdwijnt de foutmelding onmiddellijk weer zonder dat de
            // gebruiker hem ooit ziet. (Dezelfde valkuil bestond al in
            // InstallMissingFacesForSelectedFamilyAsync — daar is dit bij dezelfde gelegenheid
            // gecorrigeerd, zie §12.27.)
            await RefreshAsync();

            if (failures.Count > 0)
            {
                var summary = string.Format(
                    LocalizationManager.Instance["ErrorInstallSelectedPartiallyFailed"],
                    installedFaceCount, attemptedFaceCount, familiesToInstall.Count);
                ErrorMessage = summary + " " + string.Join(" ", failures);

                // Zie §12.29: bij een bulkinstallatie met veel mislukkingen tegelijk is de
                // statusbalk lastig in één oogopslag te overzien — het volledige overzicht staat
                // altijd ook in het logbestand.
                InstallErrorLogger.LogFailures("Geselecteerde fonts installeren (bulk)", failures);
            }
            else
            {
                StatusMessage = string.Format(
                    LocalizationManager.Instance["StatusInstallSelectedSucceeded"],
                    installedFaceCount, familiesToInstall.Count);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Vinkt alle op dit moment ZICHTBARE fonts aan voor bulkinstallatie — dus na toepassing van
    /// het huidige status-/categorie-/tag-/project-/zoekfilter (<see cref="Families"/>), niet de
    /// volledige, ongefilterde familielijst (<c>_allFamilies</c>). Herbert vroeg hier expliciet om
    /// (§12.28), vooral voor het scenario waarbij je eerst filtert op "Niet geïnstalleerd" en dan
    /// in één keer alles wilt selecteren — met deze aanpak selecteert de knop dan ook echt precies
    /// (en alleen) die niet-geïnstalleerde fonts. Families die al volledig geïnstalleerd zijn
    /// (geen zichtbaar vinkje, zie <see cref="FontFamilyViewModel.HasMissingFaces"/>) worden
    /// vanzelf overgeslagen.
    /// </summary>
    [RelayCommand]
    private void SelectAllVisibleForBulkInstall()
    {
        foreach (var family in Families)
        {
            if (family.HasMissingFaces)
            {
                family.IsCheckedForBulkInstall = true;
            }
        }
    }

    /// <summary>
    /// Zet alle aanvinkvakjes voor bulkinstallatie weer uit. Bewust over de VOLLEDIGE familielijst
    /// (niet alleen <see cref="Families"/>), zodat een selectie niet blijft "hangen" op families
    /// die je net via een ander filter hebt aangevinkt en nu niet meer ziet — zie §12.28.
    /// </summary>
    [RelayCommand]
    private void ClearBulkInstallSelection()
    {
        foreach (var family in _allFamilies)
        {
            family.IsCheckedForBulkInstall = false;
        }
    }

    private async Task InstallFileAsync(string sourceFilePath)
    {
        IsBusy = true;
        ErrorMessage = string.Empty;

        try
        {
            var installedFace = await _installService.InstallForCurrentUserAsync(sourceFilePath);

            // Zorg dat het net geïnstalleerde font na de herscan direct geselecteerd wordt,
            // zodat je meteen ziet dat het gelukt is en de "Verwijderen"-knop actief is.
            _pendingSelection = installedFace.FamilyName;

            // Bewust NIET hier al uit _discoveredFontFiles verwijderen — zie de toelichting bij
            // RebuildFamilies() (§12.28): WPF's interne fontcache pikt een zojuist geïnstalleerd
            // font soms niet meteen op, en RebuildFamilies() ruimt het bestand nu pas op zodra de
            // verse herscan hieronder het daadwerkelijk als geïnstalleerd bevestigt.
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = string.Format(LocalizationManager.Instance["ErrorInstallFailed"], ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RemoveFontAsync()
    {
        if (SelectedFace is null)
        {
            return;
        }

        if (!SelectedFace.CanRemoveWithoutElevation)
        {
            ErrorMessage = LocalizationManager.Instance["ErrorMachineScopeRemove"];
            return;
        }

        var confirmed = MessageBox.Show(
            string.Format(LocalizationManager.Instance["ConfirmRemoveMessage"], SelectedFamily?.FamilyName),
            LocalizationManager.Instance["ConfirmRemoveTitle"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirmed != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;

        var faceViewModelToRemove = SelectedFace;
        var faceToRemove = SelectedFace.Face;

        // Ontkoppel dit font meteen van de UI (lijst + detailpaneel) VOORDAT het bestand
        // daadwerkelijk van schijf verwijderd wordt — zie §12.9. Zolang een TextBlock nog een
        // FontFamily/Typeface bindt die naar dit bestand wijst, kan een muisbeweging erover
        // (hit-testing) WPF's native tekstlaag laten proberen het inmiddels verdwenen bestand
        // opnieuw te lezen, wat de hele app crasht. Door de referentie nu al los te maken is er
        // geen actieve visual meer die het bestand nodig heeft op het moment dat het verdwijnt.
        DetachFaceFromUi(faceViewModelToRemove);

        try
        {
            await _installService.RemoveAsync(faceToRemove);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = string.Format(LocalizationManager.Instance["ErrorRemoveFailed"], ex.Message);
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Haalt <paramref name="faceViewModel"/> onmiddellijk uit <see cref="Families"/>/<see cref="_allFamilies"/>
    /// en maakt de selectie leeg, zodat geen enkele actieve visual (lijstitem of detailpaneel) nog
    /// een preview rendert die verwijst naar het fontbestand dat op het punt staat verwijderd te
    /// worden. <see cref="RefreshAsync"/> herstelt de definitieve stand daarna vanuit een echte herscan.
    /// </summary>
    private void DetachFaceFromUi(FontFaceViewModel faceViewModel)
    {
        SelectedFace = null;
        SelectedFamily = null;

        var family = _allFamilies.FirstOrDefault(f => f.Faces.Contains(faceViewModel));
        if (family is null)
        {
            return;
        }

        family.Faces.Remove(faceViewModel);

        if (family.Faces.Count == 0)
        {
            _allFamilies.Remove(family);
            Families.Remove(family);
        }
    }

    /// <summary>Stelt de hoofdcategorie van het geselecteerde font handmatig in (zie §12.11).</summary>
    [RelayCommand]
    private void SetFontCategory(FontCategory category)
    {
        SelectedFamily?.SetMainCategory(category);
        RecalculateFilterCounts();
    }

    /// <summary>Stelt het licentietype van het geselecteerde font handmatig in (zie §12.11).</summary>
    [RelayCommand]
    private void SetFontLicenseType(FontLicenseType licenseType)
    {
        SelectedFamily?.SetLicenseType(licenseType);
    }

    /// <summary>
    /// Koppelt de tag uit <see cref="NewTagText"/> aan de geselecteerde familie (zie §12.16).
    /// Bestaat de tagnaam al (niet-hoofdlettergevoelig), dan wordt gewoon die bestaande tag
    /// gekoppeld in plaats van een duplicaat aan te maken — zie <see cref="FontTagStore.GetOrCreateTag"/>.
    /// </summary>
    [RelayCommand]
    private void AddTagToSelectedFamily()
    {
        if (SelectedFamily is null || string.IsNullOrWhiteSpace(NewTagText))
        {
            return;
        }

        var tag = _tagStore.GetOrCreateTag(NewTagText);
        SelectedFamily.AddTag(tag);
        NewTagText = string.Empty;
        RefreshAllTags();
    }

    /// <summary>
    /// Koppelt een bestaande, voorgestelde tag (zie <see cref="TagSuggestions"/>) direct aan de
    /// geselecteerde familie — zonder dat de gebruiker de naam eerst volledig hoeft uit te typen
    /// en op "Toevoegen" te klikken. Voorkomt zo net-iets-anders-gespelde dubbele tags (§12.17).
    /// </summary>
    [RelayCommand]
    private void AddSuggestedTag(FontTag tag)
    {
        SelectedFamily?.AddTag(tag);
        NewTagText = string.Empty;
        RefreshAllTags();
    }

    /// <summary>
    /// Ontkoppelt een tag van de geselecteerde familie. Was dit de laatste familie die de tag nog
    /// gebruikte, dan verdwijnt de tag zelf ook uit de beschikbare-tags-lijst — zie
    /// <see cref="FontTagStore.RemoveTagFromFamily"/>.
    /// </summary>
    [RelayCommand]
    private void RemoveTagFromSelectedFamily(FontTag tag)
    {
        SelectedFamily?.RemoveTag(tag);
        RefreshAllTags();
    }

    /// <summary>
    /// Ververst <see cref="AllTags"/> en <see cref="TagFilterChips"/> vanuit de database — zie de
    /// klassecommentaren bij die properties. Zet ook <see cref="SelectedTagFilter"/> terug op
    /// "alle tags" als de op dat moment actieve tagfilter niet meer bestaat (bv. omdat hij net via
    /// <see cref="RemoveTagFromSelectedFamily"/> als laatste koppeling is opgeruimd).
    /// </summary>
    private void RefreshAllTags()
    {
        AllTags = new ObservableCollection<FontTag>(_tagStore.GetAllTags());
        OnPropertyChanged(nameof(AllTags));

        if (SelectedTagFilter is { } current && AllTags.All(t => t.Id != current.Id))
        {
            SelectedTagFilter = null;
        }

        TagFilterChips.Clear();
        foreach (var tag in AllTags)
        {
            TagFilterChips.Add(new TagChipViewModel(tag) { IsSelected = SelectedTagFilter?.Id == tag.Id });
        }

        OnPropertyChanged(nameof(TagSuggestions));
        OnPropertyChanged(nameof(HasTagSuggestions));
    }

    /// <summary>
    /// Koppelt het project uit <see cref="NewProjectText"/> aan de geselecteerde familie (zie
    /// §12.18). Bestaat de projectnaam al (niet-hoofdlettergevoelig), dan wordt gewoon dat
    /// bestaande project gekoppeld in plaats van een duplicaat aan te maken — zie
    /// <see cref="FontProjectStore.GetOrCreateProject"/>.
    /// </summary>
    [RelayCommand]
    private void AddProjectToSelectedFamily()
    {
        if (SelectedFamily is null || string.IsNullOrWhiteSpace(NewProjectText))
        {
            return;
        }

        var project = _projectStore.GetOrCreateProject(NewProjectText);
        SelectedFamily.AddProject(project);
        NewProjectText = string.Empty;
        RefreshAllProjects();
    }

    /// <summary>
    /// Koppelt een bestaand, voorgesteld project (zie <see cref="ProjectSuggestions"/>) direct aan
    /// de geselecteerde familie, zonder de naam eerst volledig te hoeven uittypen.
    /// </summary>
    [RelayCommand]
    private void AddSuggestedProject(Project project)
    {
        SelectedFamily?.AddProject(project);
        NewProjectText = string.Empty;
        RefreshAllProjects();
    }

    /// <summary>
    /// Ontkoppelt een project van de geselecteerde familie. Anders dan bij tags (zie
    /// <see cref="RemoveTagFromSelectedFamily"/>) blijft het project zelf altijd bestaan, ook als
    /// dit de laatste gekoppelde familie was — zie de klassecommentaren bij <see cref="FontProjectStore"/>.
    /// </summary>
    [RelayCommand]
    private void RemoveProjectFromSelectedFamily(Project project)
    {
        SelectedFamily?.RemoveProject(project);
        RefreshAllProjects();
    }

    /// <summary>Ververst <see cref="AllProjects"/> en <see cref="ProjectFilterChips"/> vanuit de database — zelfde patroon als <see cref="RefreshAllTags"/>.</summary>
    private void RefreshAllProjects()
    {
        AllProjects = new ObservableCollection<Project>(_projectStore.GetAllProjects());
        OnPropertyChanged(nameof(AllProjects));

        if (SelectedProjectFilter is { } current && AllProjects.All(p => p.Id != current.Id))
        {
            SelectedProjectFilter = null;
        }

        ProjectFilterChips.Clear();
        foreach (var project in AllProjects)
        {
            ProjectFilterChips.Add(new ProjectChipViewModel(project) { IsSelected = SelectedProjectFilter?.Id == project.Id });
        }

        OnPropertyChanged(nameof(ProjectSuggestions));
        OnPropertyChanged(nameof(HasProjectSuggestions));
    }

    /// <summary>Rijen van het projectbeheerscherm (zie §12.23) — één per bestaand project, los van <see cref="AllProjects"/> omdat elke rij zijn eigen invoerveld/foutstatus nodig heeft.</summary>
    public ObservableCollection<ProjectSettingsRowViewModel> ProjectSettingsRows { get; } = new();

    /// <summary>Tekst in het "nieuw project"-invoerveld van het projectbeheerscherm — los van <see cref="NewProjectText"/>, dat bij het koppelen van een project aan de geselecteerde familie hoort.</summary>
    [ObservableProperty]
    private string _newSettingsProjectText = string.Empty;

    /// <summary>
    /// Bouwt <see cref="ProjectSettingsRows"/> opnieuw op vanuit de database — aangeroepen bij het
    /// openen van het projectbeheerscherm én na elke wijziging daarin (aanmaken/hernoemen/
    /// map wijzigen/verwijderen), zelfde "gewoon alles opnieuw ophalen"-aanpak als
    /// <see cref="RefreshAllProjects"/>.
    /// </summary>
    private void RefreshProjectSettingsRows()
    {
        ProjectSettingsRows.Clear();
        foreach (var project in _projectStore.GetAllProjects())
        {
            ProjectSettingsRows.Add(new ProjectSettingsRowViewModel(project, _projectStore, OnProjectSettingsChanged));
        }

        OnPropertyChanged(nameof(HasNoProjectSettingsRows));
        RefreshAllProjects();
    }

    /// <summary>Voor de lege-staat-tekst in het projectbeheerscherm ("Nog geen projecten aangemaakt.").</summary>
    public bool HasNoProjectSettingsRows => ProjectSettingsRows.Count == 0;

    private void OnProjectSettingsChanged() => RefreshProjectSettingsRows();

    /// <summary>Maakt een nieuw, nog leeg project aan (zie §12.23) — nog niet aan een font gekoppeld, in tegenstelling tot <see cref="AddProjectToSelectedFamily"/>.</summary>
    [RelayCommand]
    private void CreateEmptyProject()
    {
        if (string.IsNullOrWhiteSpace(NewSettingsProjectText))
        {
            return;
        }

        _projectStore.GetOrCreateProject(NewSettingsProjectText);
        NewSettingsProjectText = string.Empty;
        RefreshProjectSettingsRows();
    }

    /// <summary>
    /// Opent het projectbeheerscherm (zie §12.23) als modaal venster — hergebruikt bewust deze
    /// <see cref="MainViewModel"/>-instantie als <c>DataContext</c> (net als <see cref="MainWindow"/>)
    /// in plaats van een aparte ViewModel, zodat taal/thema-commando's en de projectenlijst niet
    /// dubbel hoeven te bestaan. Ná het sluiten wordt <see cref="RebuildFamilies"/> één keer
    /// aangeroepen zodat elk al geopend detailpaneel (naam, map, verwijderingen) weer klopt.
    /// </summary>
    [RelayCommand]
    private void OpenSettings()
    {
        RefreshProjectSettingsRows();

        var window = new SettingsWindow
        {
            DataContext = this,
            Owner = System.Windows.Application.Current.MainWindow
        };
        window.ShowDialog();

        RebuildFamilies();
    }

    /// <summary>
    /// Opent een mapkiezer en stelt de projectmap van <paramref name="project"/> in (zie §12.19).
    /// Zelfde commando voor "Map instellen…" (nog geen map) als "Wijzigen…" (al een map) — in
    /// beide gevallen kies je gewoon een (nieuwe) map.
    /// </summary>
    [RelayCommand]
    private void SetProjectDirectory(Project project)
    {
        var dialog = new OpenFolderDialog();

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var normalized = FontFileScanner.NormalizeFolderPath(dialog.FolderName);

        _projectStore.SetProjectDirectory(project.Id, normalized);
        UpdateProjectDirectoryEverywhere(project.Id, normalized);
        RefreshProjectDirectoryPresence();
    }

    /// <summary>Maakt de projectmap van <paramref name="project"/> weer leeg (zie §12.19) — de "Kopieer naar projectmap"-knop verdwijnt daarna weer.</summary>
    [RelayCommand]
    private void ClearProjectDirectory(Project project)
    {
        _projectStore.SetProjectDirectory(project.Id, null);
        UpdateProjectDirectoryEverywhere(project.Id, null);
        RefreshProjectDirectoryPresence();
    }

    /// <summary>
    /// Werkt de projectmap van elk al geladen <see cref="ProjectMembershipViewModel"/> dat naar dit
    /// project verwijst meteen live bij — <see cref="Project"/> is een immutable record, dus wordt
    /// een nieuwe waarde toegekend via <c>with</c>, wat via <see cref="ProjectMembershipViewModel.OnProjectChanged"/>
    /// automatisch <see cref="ProjectMembershipViewModel.Directory"/>/<see cref="ProjectMembershipViewModel.HasDirectory"/>
    /// laat bijwerken in elk geopend detailpaneel dat dit project toont. Ververst daarna ook
    /// <see cref="AllProjects"/>/<see cref="ProjectFilterChips"/> zodat de nieuwe map overal
    /// consistent is, zonder de hele familielijst opnieuw vanuit de database te laden.
    /// </summary>
    private void UpdateProjectDirectoryEverywhere(int projectId, string? directory)
    {
        foreach (var family in _allFamilies)
        {
            foreach (var membership in family.Projects)
            {
                if (membership.Project.Id == projectId)
                {
                    membership.Project = membership.Project with { Directory = directory };
                }
            }
        }

        RefreshAllProjects();
    }

    /// <summary>
    /// Kopieert alle bestanden van de geselecteerde familie naar de projectmap van
    /// <paramref name="project"/> — zie §12.19 voor het ontwerp en §12.20 voor twee fixes op basis
    /// van Herberts eigen testronde met het font "Bariol": (1) een face met een niet-bestaand of
    /// leeg bestandspad werd voorheen stilzwijgend overgeslagen (facesToCopy filterde dit VOORAF
    /// weg) — dat leverde geen enkele foutmelding op, terwijl Herbert wél alle bestanden verwacht,
    /// of anders minstens te zien waarom niet. Nu wordt zo'n face als expliciete mislukking
    /// gerapporteerd. (2) dezelfde onderliggende schijflocatie kan soms zowel als geïnstalleerde
    /// ALS als op schijf ontdekte face in <see cref="FontFamilyViewModel.Faces"/> voorkomen; zonder
    /// deduplicatie werd zo'n bestand twee keer gekopieerd, en omdat Windows-bestandsnamen
    /// hoofdletterongevoelig zijn, "won" daarbij de LAATST gekopieerde variant — inclusief diens
    /// (soms afwijkende) hoofdletters in de bestandsnaam. De app verandert zelf nooit de
    /// bestandsnaam; dedupliceren op volledig pad (hoofdletterongevoelig) voorkomt deze botsing.
    /// </summary>
    [RelayCommand]
    private void CopySelectedFamilyToProjectDirectory(Project project)
    {
        var family = SelectedFamily;

        if (family is null || string.IsNullOrWhiteSpace(project.Directory))
        {
            return;
        }

        var facesByPath = new Dictionary<string, FontFaceViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var face in family.Faces)
        {
            if (string.IsNullOrEmpty(face.FilePath))
            {
                continue;
            }

            var fullPath = System.IO.Path.GetFullPath(face.FilePath);
            if (!facesByPath.ContainsKey(fullPath))
            {
                facesByPath[fullPath] = face;
            }
        }

        if (facesByPath.Count == 0)
        {
            return;
        }

        ErrorMessage = string.Empty;

        var copiedCount = 0;
        var failures = new List<string>();

        foreach (var face in facesByPath.Values)
        {
            var fileName = System.IO.Path.GetFileName(face.FilePath!);

            if (!System.IO.File.Exists(face.FilePath))
            {
                failures.Add(string.Format(
                    LocalizationManager.Instance["ErrorCopyFailedForFile"], fileName, LocalizationManager.Instance["ErrorFileNotFound"]));
                continue;
            }

            try
            {
                var destination = System.IO.Path.Combine(project.Directory!, fileName);
                System.IO.File.Copy(face.FilePath!, destination, overwrite: true);
                copiedCount++;
            }
            catch (Exception ex)
            {
                failures.Add(string.Format(
                    LocalizationManager.Instance["ErrorCopyFailedForFile"], fileName, ex.Message));
            }
        }

        if (failures.Count > 0)
        {
            var summary = string.Format(
                LocalizationManager.Instance["ErrorCopyPartiallyFailed"], copiedCount, facesByPath.Count);
            ErrorMessage = summary + " " + string.Join(" ", failures);
        }
        else
        {
            StatusMessage = string.Format(LocalizationManager.Instance["StatusCopySucceeded"], copiedCount, project.Name);
        }

        RefreshProjectDirectoryPresence();
    }

    /// <summary>
    /// Werkt voor elke projectkoppeling van de geselecteerde familie
    /// <see cref="ProjectMembershipViewModel.FilesPresentInDirectory"/> bij (zie §12.20): een
    /// zuivere aanwezigheidscontrole op bestandsnaam, zodat de UI kan tonen dat de bestanden al
    /// gekopieerd zijn zonder dat de gebruiker daarvoor "Kopieer naar projectmap" opnieuw hoeft te
    /// proberen. Wordt aangeroepen na het selecteren van een familie en na elke actie die de
    /// projectmap of de kopie kan beïnvloeden (kopiëren, map instellen/wijzigen/leegmaken).
    /// </summary>
    private void RefreshProjectDirectoryPresence()
    {
        var family = SelectedFamily;
        if (family is null)
        {
            return;
        }

        var sourceFileNames = family.Faces
            .Where(f => !string.IsNullOrEmpty(f.FilePath) && System.IO.File.Exists(f.FilePath))
            .Select(f => System.IO.Path.GetFileName(f.FilePath!))
            .ToList();

        foreach (var membership in family.Projects)
        {
            if (string.IsNullOrWhiteSpace(membership.Directory) || sourceFileNames.Count == 0)
            {
                membership.FilesPresentInDirectory = false;
                continue;
            }

            membership.FilesPresentInDirectory = sourceFileNames.All(name =>
                System.IO.File.Exists(System.IO.Path.Combine(membership.Directory!, name)));
        }
    }

    [RelayCommand]
    private async Task AddWatchedFolderAsync()
    {
        var dialog = new OpenFolderDialog();

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var normalized = FontFileScanner.NormalizeFolderPath(dialog.FolderName);

        if (WatchedDirectories.Any(d => string.Equals(FontFileScanner.NormalizeFolderPath(d), normalized, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        WatchedDirectories.Add(normalized);
        _settingsService.Current.WatchedDirectories.Add(normalized);
        await _settingsService.SaveAsync();

        await ScanSingleDirectoryAsync(normalized, CancellationToken.None);
    }

    [RelayCommand]
    private async Task RemoveWatchedFolderAsync(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        var normalized = FontFileScanner.NormalizeFolderPath(directory);

        WatchedDirectories.Remove(directory);
        _settingsService.Current.WatchedDirectories.RemoveAll(d =>
            string.Equals(FontFileScanner.NormalizeFolderPath(d), normalized, StringComparison.OrdinalIgnoreCase));
        await _settingsService.SaveAsync();

        var staleKeys = _discoveredFontFiles.Keys
            .Where(path => path.StartsWith(normalized, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var key in staleKeys)
        {
            _discoveredFontFiles.Remove(key);
        }

        RebuildFamilies();
    }

    /// <summary>Scant alle gekoppelde mappen (opnieuw) op de achtergrond naar (nog) niet-geïnstalleerde fontbestanden.</summary>
    private async Task ScanWatchedDirectoriesAsync()
    {
        if (WatchedDirectories.Count == 0)
        {
            return;
        }

        _diskScanCts?.Cancel();
        var cts = new CancellationTokenSource();
        _diskScanCts = cts;

        IsScanningDisk = true;

        try
        {
            foreach (var directory in WatchedDirectories.ToList())
            {
                if (cts.Token.IsCancellationRequested)
                {
                    break;
                }

                await ScanSingleDirectoryAsync(directory, cts.Token);
            }
        }
        finally
        {
            if (_diskScanCts == cts)
            {
                IsScanningDisk = false;
                _diskScanCts = null;
            }

            // Vangnet (zie §12.22): deze achtergrondscan bouwt de familielijst (en dus de
            // projectkaarten) mogelijk nog een keer opnieuw op ná de initiële weergave. Herhaal
            // hier de taalinstelling, zodat alle op dat moment net (opnieuw) opgebouwde bindingen
            // gegarandeerd de juiste taal tonen, ongeacht op welke thread of op welk moment ze
            // zijn aangemaakt.
            LocalizationManager.Instance.SetLanguage(_settingsService.Current.Language);
        }
    }

    private async Task ScanSingleDirectoryAsync(string directory, CancellationToken cancellationToken)
    {
        // Toon eerst een eventueel gecachede stand (snel zichtbaar), en herscan daarna live op
        // de achtergrond — zelfde tweetrapspatroon als SVGViewer's ScanIndexCacheService.
        if (_driveIndexCacheService.TryLoad(directory, out var cached) && cached.Files.Count > 0)
        {
            MergeDiscoveredIndex(cached);
            RebuildFamilies();
        }

        try
        {
            var progress = new Progress<FontDriveScanProgress>(p =>
            {
                DiskScanStatusMessage = string.Format(
                    LocalizationManager.Instance["StatusScanning"], p.FoldersScanned, p.FontFilesFound);
            });

            var freshIndex = await _driveIndexService.BuildIndexAsync(directory, progress, cancellationToken);
            MergeDiscoveredIndex(freshIndex);
            _driveIndexCacheService.Save(freshIndex);
            RebuildFamilies();
        }
        catch (OperationCanceledException)
        {
            // Scan bewust afgebroken (nieuwe scan gestart of app afgesloten) — geen fout.
        }
    }

    private void MergeDiscoveredIndex(DiscoveredFontIndex index)
    {
        foreach (var kvp in index.Files)
        {
            _discoveredFontFiles[kvp.Key] = kvp.Value;
        }
    }

    [RelayCommand]
    private async Task SetLanguageAsync(string cultureName)
    {
        LocalizationManager.Instance.SetLanguage(cultureName);
        _settingsService.Current.Language = cultureName;
        await _settingsService.SaveAsync();
    }

    [RelayCommand]
    private async Task SetThemeAsync(string themeName)
    {
        ThemeManager.ApplyTheme(themeName);
        _settingsService.Current.Theme = themeName;
        await _settingsService.SaveAsync();
    }
}
