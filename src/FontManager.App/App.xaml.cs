using System.Windows;
using System.Windows.Threading;
using FontManager.App.Localization;
using FontManager.App.ViewModels;
using FontManager.App.Views;
using FontManager.Core.Services;
using FontManager.Core.Settings;

namespace FontManager.App;

/// <summary>
/// Compositieroot van de applicatie: bouwt de services en het hoofdvenster op en
/// initialiseert taal/thema voordat de gebruiker iets ziet.
/// </summary>
public partial class App : System.Windows.Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Vangnet: zonder deze handler laat WPF elke onverwachte fout op de UI-thread de hele
        // app hard laten crashen (zie §12.9) — bv. wanneer een lettertypebestand van schijf
        // verdwijnt terwijl er nog een TextBlock naar dat font verwijst en de muis erover
        // beweegt (hit-testing leest dan het bestand opnieuw, vindt het niet meer, en WPF's
        // eigen tekstlaag gooit een FileNotFoundException die nergens wordt opgevangen). We
        // proberen de bron van zo'n fout zoveel mogelijk te voorkomen (zie MainViewModel.
        // RemoveFontAsync), maar dit is de laatste vangrail: toon de fout en laat de app door
        // blijven draaien in plaats van keihard af te sluiten.
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var settingsService = new JsonSettingsService();
        var appInstalledRegistry = new AppInstalledFontsRegistry();
        var scanService = new FontScanService(appInstalledRegistry);
        var installService = new FontInstallService(appInstalledRegistry);
        var driveIndexService = new FontDriveIndexService();
        var driveIndexCacheService = new FontDriveIndexCacheService();
        var classificationStore = new FontClassificationStore();
        var tagStore = new FontTagStore();
        var projectStore = new FontProjectStore();

        var mainViewModel = new MainViewModel(
            scanService, installService, settingsService, driveIndexService, driveIndexCacheService,
            classificationStore, tagStore, projectStore);
        var mainWindow = new MainWindow { DataContext = mainViewModel };

        MainWindow = mainWindow;

        // BELANGRIJK (zie §12.21): taal/thema moeten vaststaan VÓÓRDAT het venster wordt getoond.
        // Vroeger gebeurde dit pas binnen InitializeAsync, ná mainWindow.Show() — waardoor WPF al
        // met de allereerste render-/bindingpas kon beginnen (ook voor pas later dynamisch
        // opgebouwde content, zoals de projectkaarten) terwijl de opgeslagen taal nog niet was
        // toegepast. Herbert zag daardoor bij het opstarten de teksten in elke projectkaart in de
        // systeemstandaardtaal staan in plaats van de opgeslagen taal, tot hij zelf een keer de
        // taal wisselde. Deze fase is licht (alleen instellingen lezen), dus vertraagt de eerste
        // weergave van het venster niet merkbaar.
        await mainViewModel.LoadSettingsAndApplyLanguageAndThemeAsync();

        mainWindow.Show();

        await mainViewModel.InitializeAsync();

        // Vangnet (zie §12.22): InitializeAsync start op de achtergrond nog een niet-afgewachte
        // schijfscan (ScanWatchedDirectoriesAsync) die de familielijst en dus ook de projectkaarten
        // opnieuw kan opbouwen. Mocht daarbij, om welke reden dan ook, ergens nog een verkeerde
        // taal gebruikt worden, dan herstelt deze extra taalwissel dat automatisch — op precies
        // dezelfde manier als wanneer Herbert zelf handmatig van taal wisselt (waarvan hij
        // bevestigde dat dat de tekst altijd meteen corrigeert).
        LocalizationManager.Instance.SetLanguage(settingsService.Current.Language);
    }

    // Laatst getoonde foutmelding + tijdstip, om een spervuur van identieke dialogen te
    // voorkomen (zie §12.10): zolang een niet meer bestaand fontbestand nog ergens in de UI
    // hangt, triggert elke muisbeweging over dat lijstitem opnieuw dezelfde hit-testing-fout.
    private static string? _lastUnhandledExceptionMessage;
    private static DateTime _lastUnhandledExceptionShownAtUtc;

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Altijd meteen afhandelen zodat de app blijft draaien, ook als we de dialoog hieronder
        // overslaan omdat het een duplicaat is.
        e.Handled = true;

        var now = DateTime.UtcNow;
        var isDuplicate =
            string.Equals(_lastUnhandledExceptionMessage, e.Exception.Message, StringComparison.Ordinal) &&
            (now - _lastUnhandledExceptionShownAtUtc) < TimeSpan.FromSeconds(5);

        _lastUnhandledExceptionMessage = e.Exception.Message;
        _lastUnhandledExceptionShownAtUtc = now;

        if (isDuplicate)
        {
            // Dezelfde fout is hoogstwaarschijnlijk al gemeld (bv. herhaalde hit-testing over
            // hetzelfde lijstitem bij muisbeweging) — een nieuwe dialoog per beweging voegt
            // niets toe en blokkeert alleen de UI.
            return;
        }

        MessageBox.Show(
            string.Format(LocalizationManager.Instance["ErrorUnexpected"], e.Exception.Message),
            LocalizationManager.Instance["ErrorTitle"],
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }
}
