using System.IO;

namespace FontManager.Core.Services;

/// <summary>
/// Schrijft installatie-/kopieermislukkingen weg naar een logbestand
/// (<c>%AppData%\FontManager\logs\install-errors.log</c>), zodat je na een actie met veel
/// mislukkingen tegelijk (met name een bulkinstallatie, zie §12.27/§12.29) altijd het volledige
/// overzicht kunt terugvinden — ook als de statusbalk in de app op dat moment niet alles leesbaar
/// toont. Loggen mag nooit de eigenlijke actie zelf laten mislukken: een schrijffout in het
/// logbestand (bv. schijf vol, geen rechten) wordt hier bewust stil genegeerd.
/// </summary>
public static class InstallErrorLogger
{
    private static readonly object WriteLock = new();

    public static void LogFailures(string actionLabel, IReadOnlyList<string> failureMessages)
    {
        if (failureMessages.Count == 0)
        {
            return;
        }

        try
        {
            var logFolder = GetLogFolder();
            Directory.CreateDirectory(logFolder);
            var logFile = Path.Combine(logFolder, "install-errors.log");

            var lines = new List<string>
            {
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {actionLabel} — {failureMessages.Count} mislukking(en):"
            };
            lines.AddRange(failureMessages.Select(m => $"    {m}"));
            lines.Add(string.Empty);

            lock (WriteLock)
            {
                File.AppendAllLines(logFile, lines);
            }
        }
        catch (Exception)
        {
            // Bewust genegeerd — zie de klassendocumentatie hierboven.
        }
    }

    public static string GetLogFilePath() => Path.Combine(GetLogFolder(), "install-errors.log");

    private static string GetLogFolder()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "FontManager", "logs");
    }
}
