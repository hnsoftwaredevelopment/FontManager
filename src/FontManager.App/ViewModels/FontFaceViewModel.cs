using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using FontManager.Core.Models;
using FontManager.Core.Services;

namespace FontManager.App.ViewModels;

/// <summary>
/// UI-vriendelijke wrapper rond <see cref="InstalledFontFace"/> met kant-en-klare WPF-typografiewaarden.
/// </summary>
public sealed class FontFaceViewModel : ObservableObject
{
    // Lazy: alleen berekend als het detailpaneel het character-overzicht daadwerkelijk opvraagt,
    // en daarna gecachet zodat elke binding-herevaluatie niet opnieuw de glyphtabel doorzoekt.
    private IReadOnlyList<CharacterCategoryViewModel>? _characterCategories;

    public FontFaceViewModel(InstalledFontFace face)
    {
        Face = face;
    }

    public InstalledFontFace Face { get; }

    public string FaceName => Face.FaceName;

    public string WeightLabel => Face.WeightLabel;

    public string StretchLabel => Face.StretchLabel;

    public bool IsItalic => Face.IsItalic;

    public string? FilePath => Face.FilePath;

    /// <summary>Bestandsformaat, bv. "TTF"/"OTF" (zie §2 punt 4: "Type" in de metadata-weergave).</summary>
    public string FileFormat => Face.FileFormat ?? "?";

    /// <summary>
    /// Het (basis-)character-overzicht voor dit font (zie §2 punt 5): per categorie alleen de
    /// tekens uit <see cref="CharacterSetCatalog"/> die dit font daadwerkelijk bevat. Categorieën
    /// zonder enig ondersteund teken worden weggelaten. Levert een lege lijst op als de glyphtabel
    /// van dit font niet gelezen kan worden (bv. een corrupt of onvindbaar bestand).
    /// </summary>
    public IReadOnlyList<CharacterCategoryViewModel> CharacterCategories => _characterCategories ??= BuildCharacterCategories();

    /// <summary>True als er voor dit font geen enkele categorie met ondersteunde tekens gevonden is.</summary>
    public bool NoCharacterOverviewAvailable => CharacterCategories.Count == 0;

    private IReadOnlyList<CharacterCategoryViewModel> BuildCharacterCategories()
    {
        var results = new List<CharacterCategoryViewModel>();

        if (!TryGetGlyphTypeface(out var glyphTypeface))
        {
            return results;
        }

        foreach (var category in CharacterSetCatalog.Categories)
        {
            var supported = new string(category.Characters.Where(c => glyphTypeface.CharacterToGlyphMap.ContainsKey(c)).ToArray());

            if (supported.Length > 0)
            {
                results.Add(new CharacterCategoryViewModel(category.LabelKey, supported));
            }
        }

        return results;
    }

    /// <summary>
    /// Zoekt de daadwerkelijke <see cref="GlyphTypeface"/> op die WPF voor deze face zou gebruiken
    /// (zelfde familie/gewicht/stijl-combinatie als de preview), zodat we in de glyphtabel kunnen
    /// opzoeken welke tekens dit specifieke fontbestand daadwerkelijk bevat. Net als bij de
    /// preview (zie <see cref="PreviewFontFamily"/>) wordt bewust geen exacte breedte (Stretch)
    /// meegegeven — WPF kiest dan zelf de best passende face binnen de familie, precies zoals de
    /// rest van het detailpaneel dat al doet.
    /// </summary>
    private bool TryGetGlyphTypeface(out GlyphTypeface glyphTypeface)
    {
        try
        {
            var typeface = new Typeface(PreviewFontFamily, FontStyle, FontWeight, FontStretches.Normal);
            return typeface.TryGetGlyphTypeface(out glyphTypeface!);
        }
        catch (Exception)
        {
            glyphTypeface = null!;
            return false;
        }
    }

    /// <summary>
    /// Leest de licentie-omschrijving, het copyright-veld en de embedding-rechten rechtstreeks uit
    /// het fontbestand en geeft op basis daarvan een voorgesteld licentietype — zie
    /// <see cref="FontLicenseHeuristic"/> en §12.12 van het ontwerp. Gebruikt dezelfde
    /// <see cref="GlyphTypeface"/>-opbouw als het character-overzicht (<see cref="TryGetGlyphTypeface"/>);
    /// geeft <see cref="FontLicenseType.Unknown"/> als het bestand niet gelezen kan worden.
    /// </summary>
    public FontLicenseType SuggestLicenseType()
    {
        if (!TryGetGlyphTypeface(out var glyphTypeface))
        {
            return FontLicenseType.Unknown;
        }

        var licenseDescription = FirstAvailable(glyphTypeface.LicenseDescriptions);
        var copyrightNotice = FirstAvailable(glyphTypeface.Copyrights);

        return FontLicenseHeuristic.Suggest(licenseDescription, copyrightNotice, glyphTypeface.EmbeddingRights);
    }

    /// <summary>Kiest, als die er is, de Engelstalige waarde uit een per-cultuur naam-tabelveld
    /// (de meeste licentie-/copyrightteksten zijn Engelstalig); anders gewoon de eerste
    /// beschikbare taal in het fontbestand.</summary>
    private static string? FirstAvailable(IDictionary<System.Globalization.CultureInfo, string> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        foreach (var entry in values)
        {
            if (entry.Key.TwoLetterISOLanguageName == "en")
            {
                return entry.Value;
            }
        }

        return values.Values.First();
    }

    public FontInstallScope Scope => Face.Scope;

    public bool CanRemoveWithoutElevation => Face.CanRemoveWithoutElevation;

    /// <summary>True als deze face daadwerkelijk geïnstalleerd is (ongeacht scope).</summary>
    public bool IsInstalled => Face.IsInstalled;

    /// <summary>True als deze face (nog) niet geïnstalleerd is, maar op schijf is gevonden.</summary>
    public bool IsNotInstalled => !Face.IsInstalled;

    public FontWeight FontWeight => FontWeight.FromOpenTypeWeight(Face.Weight <= 0 ? 400 : Face.Weight);

    public FontStyle FontStyle => Face.IsItalic ? FontStyles.Italic : FontStyles.Normal;

    /// <summary>
    /// Font-family voor previewdoeleinden. Voor geïnstalleerde faces is dit gewoon de familienaam
    /// (WPF zoekt die op in de systeemcollectie). Voor (nog) niet-geïnstalleerde faces gebruiken we
    /// WPF's "private font"-URI-syntax (map-URI + "./#Familienaam") zodat het bestand rechtstreeks
    /// vanaf schijf gerenderd kan worden, zonder het eerst te installeren.
    /// </summary>
    public FontFamily PreviewFontFamily
    {
        get
        {
            if (Face.IsInstalled || string.IsNullOrEmpty(Face.FilePath))
            {
                return new FontFamily(Face.FamilyName);
            }

            var folder = System.IO.Path.GetDirectoryName(Face.FilePath);
            if (string.IsNullOrEmpty(folder))
            {
                return new FontFamily(Face.FamilyName);
            }

            try
            {
                var normalizedFolder = folder.EndsWith("\\", StringComparison.Ordinal) ? folder : folder + "\\";
                var folderUri = new Uri(normalizedFolder, UriKind.Absolute);
                return new FontFamily(folderUri, "./#" + Face.FamilyName);
            }
            catch (Exception)
            {
                // Onverwacht ongeldige map/URI: val terug op de gewone (mogelijk niet-oplosbare) naam
                // in plaats van de hele preview te laten crashen.
                return new FontFamily(Face.FamilyName);
            }
        }
    }
}
