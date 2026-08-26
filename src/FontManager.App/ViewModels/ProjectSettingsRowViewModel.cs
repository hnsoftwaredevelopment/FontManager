using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FontManager.App.Localization;
using FontManager.Core.Models;
using FontManager.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace FontManager.App.ViewModels;

/// <summary>
/// Eén rij in het projectbeheerscherm (zie §12.23): naam hernoemen, projectmap beheren en het
/// project volledig verwijderen. Zelfstandige ViewModel — zelfde reden als
/// <see cref="ProjectMembershipViewModel"/>: elke rij heeft zijn eigen invoerveld (voor de nieuwe
/// naam) en foutstatus nodig, zonder omweg via <see cref="MainViewModel"/>.
///
/// Bewust geen live propagatie naar de al geladen <see cref="FontFamilyViewModel"/>-instanties
/// vanuit deze rij zelf: het projectbeheerscherm is een modaal venster (blokkeert het
/// hoofdvenster zolang het open staat), dus <see cref="MainViewModel"/> hoeft alleen ná het
/// sluiten van dit venster één keer <c>RebuildFamilies()</c> aan te roepen om alles (naam, map,
/// verwijderingen) weer overal consistent te maken — zie <see cref="MainViewModel.OpenSettings"/>.
/// </summary>
public sealed partial class ProjectSettingsRowViewModel : ObservableObject
{
    private readonly FontProjectStore _projectStore;
    private readonly Action _onChanged;

    public ProjectSettingsRowViewModel(Project project, FontProjectStore projectStore, Action onChanged)
    {
        _project = project;
        _projectStore = projectStore;
        _onChanged = onChanged;
        _editableName = project.Name;
    }

    [ObservableProperty]
    private Project _project;

    /// <summary>Tekst in het hernoem-invoerveld — pas doorgevoerd na <see cref="Rename"/>, niet live tijdens het typen.</summary>
    [ObservableProperty]
    private string _editableName;

    /// <summary>Foutmelding bij een mislukte hernoeming (bv. naam bestaat al) — leeg als er niets mis is.</summary>
    [ObservableProperty]
    private string _errorMessage = string.Empty;

    public string? Directory => Project.Directory;

    public bool HasDirectory => !string.IsNullOrWhiteSpace(Directory);

    public bool HasNoDirectory => !HasDirectory;

    partial void OnProjectChanged(Project value)
    {
        OnPropertyChanged(nameof(Directory));
        OnPropertyChanged(nameof(HasDirectory));
        OnPropertyChanged(nameof(HasNoDirectory));
    }

    /// <summary>Slaat <see cref="EditableName"/> op als nieuwe projectnaam. Geen effect als de tekst leeg is of ongewijzigd.</summary>
    [RelayCommand]
    private void Rename()
    {
        var trimmed = EditableName.Trim();

        if (string.IsNullOrWhiteSpace(trimmed) || string.Equals(trimmed, Project.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            _projectStore.RenameProject(Project.Id, trimmed);
            ErrorMessage = string.Empty;
            _onChanged();
        }
        catch (SqliteException)
        {
            // Meestal de UNIQUE-constraint op Name (COLLATE NOCASE) — een project met deze naam
            // bestaat al. EditableName blijft staan zodat Herbert een andere naam kan proberen.
            ErrorMessage = LocalizationManager.Instance["ErrorProjectNameAlreadyExists"];
        }
    }

    /// <summary>Opent een mapkiezer en stelt de projectmap in — zelfde patroon als <see cref="MainViewModel.SetProjectDirectory"/>.</summary>
    [RelayCommand]
    private void SetDirectory()
    {
        var dialog = new OpenFolderDialog();

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var normalized = FontFileScanner.NormalizeFolderPath(dialog.FolderName);

        _projectStore.SetProjectDirectory(Project.Id, normalized);
        Project = Project with { Directory = normalized };
        _onChanged();
    }

    /// <summary>Maakt de projectmap weer leeg.</summary>
    [RelayCommand]
    private void ClearDirectory()
    {
        _projectStore.SetProjectDirectory(Project.Id, null);
        Project = Project with { Directory = null };
        _onChanged();
    }

    /// <summary>
    /// Verwijdert dit project volledig, na expliciete bevestiging — anders dan het loskoppelen van
    /// één familie (zie <see cref="MainViewModel.RemoveProjectFromSelectedFamily"/>) is dit
    /// onomkeerbaar en raakt het ALLE gekoppelde families en hun gebruikslabels tegelijk.
    /// </summary>
    [RelayCommand]
    private void Delete()
    {
        var result = System.Windows.MessageBox.Show(
            string.Format(LocalizationManager.Instance["ConfirmDeleteProjectMessage"], Project.Name),
            LocalizationManager.Instance["ConfirmDeleteProjectTitle"],
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (result != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        _projectStore.DeleteProject(Project.Id);
        _onChanged();
    }
}
