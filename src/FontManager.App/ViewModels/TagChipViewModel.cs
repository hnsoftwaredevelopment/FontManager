using CommunityToolkit.Mvvm.ComponentModel;
using FontManager.Core.Models;

namespace FontManager.App.ViewModels;

/// <summary>
/// UI-vriendelijke wrapper rond één tag voor de tag-filterknoppen boven de fontlijst (zie
/// §12.17: Herbert vroeg om tags — net als categorieën — terug te vinden in het linkerpaneel).
/// Bewust een eigen <see cref="IsSelected"/>-property per chip (in plaats van in de XAML een
/// <see cref="MainViewModel.SelectedTagFilter"/> te vergelijken met de tag van elk item, wat een
/// converter zou vergen) — <see cref="MainViewModel.RefreshAllTags"/> zet deze property bij elke
/// wijziging van het actieve tagfilter, waarna de knop-stijl er via een simpele DataTrigger op kan reageren.
/// </summary>
public sealed partial class TagChipViewModel : ObservableObject
{
    public TagChipViewModel(FontTag tag)
    {
        Tag = tag;
    }

    public FontTag Tag { get; }

    public string Name => Tag.Name;

    [ObservableProperty]
    private bool _isSelected;
}
