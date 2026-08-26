using System.ComponentModel;
using System.Globalization;
using FontManager.App.Resources;

namespace FontManager.App.Localization;

/// <summary>
/// Houdt de actieve UI-taal bij en stelt vertaalde teksten beschikbaar via een indexer,
/// zodat XAML-bindings automatisch verversen wanneer de taal wisselt (geen herstart nodig).
/// </summary>
public sealed class LocalizationManager : INotifyPropertyChanged
{
    public static LocalizationManager Instance { get; } = new();

    /// <summary>
    /// Expliciet bijgehouden actieve cultuur (zie §12.22). Bewust NIET rechtstreeks
    /// <see cref="CultureInfo.CurrentUICulture"/> in de indexer gebruikt: dat is een AMBIENT,
    /// PER-THREAD eigenschap die op een andere thread of op een ander moment een andere waarde
    /// kan hebben dan wat <see cref="SetLanguage"/> heeft ingesteld (bv. de systeemstandaardtaal
    /// op een thread waar nog nooit <see cref="SetLanguage"/> is aangeroepen, zoals een
    /// achtergrond-thread van een schijfscan). Dat bleek de oorzaak van een meertaligheidsbug die
    /// alleen bij het opstarten optrad, alleen bij dynamisch opgebouwde content (de projectkaarten),
    /// en die door elke taalwissel werd "gefixt" — de wissel zette op dát moment de AMBIENT
    /// thread-cultuur van de UI-thread wel goed, maar de onderliggende kwetsbaarheid bleef
    /// bestaan. Door hier een eigen veld te gebruiken dat UITSLUITEND door <see cref="SetLanguage"/>
    /// wordt gewijzigd, maakt het niet meer uit op welke thread of op welk moment een binding
    /// wordt geëvalueerd: het resultaat is altijd de laatst ingestelde taal.
    /// </summary>
    private CultureInfo _activeCulture = CultureInfo.CurrentUICulture;

    private LocalizationManager()
    {
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Haalt de vertaalde tekst voor <paramref name="key"/> op in de actieve taal.</summary>
    public string this[string key] => Strings.ResourceManager.GetString(key, _activeCulture) ?? key;

    public string CurrentLanguage => _activeCulture.Name;

    /// <summary>Wisselt de actieve UI-taal en vernieuwt alle gebonden teksten in de UI.</summary>
    public void SetLanguage(string cultureName)
    {
        var culture = new CultureInfo(cultureName);
        _activeCulture = culture;

        // Ook de thread-cultuur zetten, voor .NET/WPF-onderdelen die wél op de ambient
        // CultureInfo.CurrentCulture/CurrentUICulture vertrouwen (bv. getal-, datum- en
        // valutanotatie). DefaultThreadCurrent(UI)Culture zorgt ervoor dat ook NIEUWE threads
        // (bv. threadpool-threads van een achtergrondscan, zie §12.22) deze taal als standaard
        // krijgen in plaats van de systeemstandaard.
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;

        // "Item[]" is de WPF-conventie om alle indexer-bindingen te laten verversen.
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
    }
}
