namespace FontManager.App.ViewModels;

/// <summary>
/// Eén optie in de thema-combobox van het instellingenscherm (zie §12.24) — de interne themanaam
/// (zoals <see cref="Themes.ThemeManager"/> die kent, bv. "DarkBlue") plus de resx-sleutel voor de
/// vertaalde weergavenaam. Zelfde reden als <see cref="CharacterCategoryViewModel"/>: een losse
/// resx-sleutel per item, live vertaald via <see cref="Converters.LocalizedKeyMultiConverter"/> in
/// plaats van de gewone <see cref="Localization.LocExtension"/> (die alleen statische sleutels in
/// XAML aankan, geen data-gebonden lijsten).
/// </summary>
public sealed class ThemeOptionViewModel
{
    public ThemeOptionViewModel(string value, string labelKey)
    {
        Value = value;
        LabelKey = labelKey;
    }

    public string Value { get; }

    public string LabelKey { get; }
}
