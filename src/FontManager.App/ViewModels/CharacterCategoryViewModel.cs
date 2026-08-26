namespace FontManager.App.ViewModels;

/// <summary>
/// UI-vriendelijke wrapper rond één categorie van het character-overzicht: de resx-sleutel voor
/// de categorienaam (zie <see cref="Converters.LocalizedKeyMultiConverter"/> voor hoe deze
/// live meewisselt met de taal) en de tekens uit die categorie die het geselecteerde font
/// daadwerkelijk bevat, al met spaties ertussen zodat ze los van elkaar leesbaar zijn.
/// </summary>
public sealed class CharacterCategoryViewModel
{
    public CharacterCategoryViewModel(string labelKey, string supportedCharacters)
    {
        LabelKey = labelKey;
        DisplayCharacters = string.Join(" ", supportedCharacters.ToCharArray());
    }

    public string LabelKey { get; }

    public string DisplayCharacters { get; }
}
