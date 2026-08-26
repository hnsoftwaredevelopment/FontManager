using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FontManager.Core.Models;
using FontManager.Core.Services;

namespace FontManager.App.ViewModels;

/// <summary>
/// Eén projectkoppeling van een specifieke fontfamilie, met de eigen gebruikscontext-labels van
/// díe koppeling (zie §12.18: Herbert wil per font binnen een project kunnen aangeven wáár hij het
/// gebruikt, bv. "Applicatie Header" of "Help teksten" — dezelfde familie kan binnen hetzelfde
/// project op meerdere plekken tegelijk gebruikt worden) en, sinds §12.19, de projectmap van dat
/// project (voor de "Kopieer naar projectmap"-knop). Zelfstandige ViewModel (in plaats van deze
/// logica in <see cref="MainViewModel"/> of <see cref="FontFamilyViewModel"/> onder te brengen)
/// omdat elke koppeling zijn eigen invoerveld en add/remove-commando's voor gebruikslabels nodig
/// heeft — de XAML bindt dan rechtstreeks op het item zelf, zonder omweg via de hoofd-ViewModel.
/// </summary>
public sealed partial class ProjectMembershipViewModel : ObservableObject
{
    private readonly FontProjectStore _projectStore;
    private readonly string _familyName;

    public ProjectMembershipViewModel(Project project, IEnumerable<string> usages, string familyName, FontProjectStore projectStore)
    {
        Project = project;
        _familyName = familyName;
        _projectStore = projectStore;
        Usages = new ObservableCollection<string>(usages);
    }

    /// <summary>
    /// Het gekoppelde project, inclusief eventuele projectmap (zie §12.19). Bewust een
    /// <c>[ObservableProperty]</c> (in plaats van een get-only property zoals in eerdere versies):
    /// wanneer <see cref="MainViewModel"/> de projectmap van dit project wijzigt, wordt hier een
    /// nieuwe <see cref="Models.Project"/>-waarde toegekend (records zijn immutable) zodat
    /// <see cref="Directory"/> en <see cref="HasDirectory"/> meteen live bijwerken in elk geopend
    /// detailpaneel dat dit project toont.
    /// </summary>
    [ObservableProperty]
    private Project _project;

    public string Name => Project.Name;

    /// <summary>
    /// Ingestelde projectmap (zie §12.19) — een map waarnaar de bestanden van dit font met één
    /// klik gekopieerd kunnen worden, bv. de resources-map van een C#-project. <c>null</c> als er
    /// nog geen map is gekozen.
    /// </summary>
    public string? Directory => Project.Directory;

    public bool HasDirectory => !string.IsNullOrWhiteSpace(Directory);

    public bool HasNoDirectory => !HasDirectory;

    partial void OnProjectChanged(Project value)
    {
        OnPropertyChanged(nameof(Directory));
        OnPropertyChanged(nameof(HasDirectory));
        OnPropertyChanged(nameof(HasNoDirectory));
    }

    /// <summary>
    /// True zodra de bestanden van de geselecteerde familie al (onder dezelfde bestandsnaam) in
    /// <see cref="Directory"/> staan (zie §12.20) — bijgewerkt door
    /// <c>MainViewModel.RefreshProjectDirectoryPresence</c>, o.a. na het selecteren van een familie
    /// en na "Kopieer naar projectmap". Bewust alleen een aanwezigheidscontrole, geen
    /// datum-/inhoudsvergelijking: Herbert gaf zelf aan dat "verouderd" niet gedetecteerd hoeft te
    /// worden, alleen of de bestanden er al staan — zodat je niet blijft klikken op de kopieerknop
    /// zonder te zien dat dit al gebeurd is.
    /// </summary>
    [ObservableProperty]
    private bool _filesPresentInDirectory;

    /// <summary>Gebruikscontext-labels van deze familie binnen dit project, bv. "Applicatie Header".</summary>
    public ObservableCollection<string> Usages { get; }

    /// <summary>Tekst in het "nieuw gebruikslabel"-invoerveld van déze projectkoppeling.</summary>
    [ObservableProperty]
    private string _newUsageText = string.Empty;

    /// <summary>Voegt <see cref="NewUsageText"/> toe als nieuw gebruikslabel voor deze koppeling. Geen effect bij een leeg of al bestaand label.</summary>
    [RelayCommand]
    private void AddUsage()
    {
        if (string.IsNullOrWhiteSpace(NewUsageText))
        {
            return;
        }

        var text = NewUsageText.Trim();

        if (!Usages.Contains(text, StringComparer.CurrentCultureIgnoreCase))
        {
            _projectStore.AddUsageToFamilyProject(_familyName, Project.Id, text);
            Usages.Add(text);
        }

        NewUsageText = string.Empty;
    }

    /// <summary>Ontkoppelt <paramref name="usage"/> van deze specifieke (familie, project)-koppeling.</summary>
    [RelayCommand]
    private void RemoveUsage(string usage)
    {
        _projectStore.RemoveUsageFromFamilyProject(_familyName, Project.Id, usage);
        Usages.Remove(usage);
    }
}
