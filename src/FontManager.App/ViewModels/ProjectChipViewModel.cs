using CommunityToolkit.Mvvm.ComponentModel;
using FontManager.Core.Models;

namespace FontManager.App.ViewModels;

/// <summary>
/// UI-vriendelijke wrapper rond één project voor de project-filterknoppen boven de fontlijst (zie
/// §12.18) — exact dezelfde aanpak als <see cref="TagChipViewModel"/> voor tags in §12.17: een
/// eigen <see cref="IsSelected"/>-property per chip voorkomt dat de XAML een converter nodig heeft
/// om de chip te vergelijken met <see cref="MainViewModel.SelectedProjectFilter"/>.
/// </summary>
public sealed partial class ProjectChipViewModel : ObservableObject
{
    public ProjectChipViewModel(Project project)
    {
        Project = project;
    }

    public Project Project { get; }

    public string Name => Project.Name;

    [ObservableProperty]
    private bool _isSelected;
}
