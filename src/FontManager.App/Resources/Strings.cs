using System.Resources;

namespace FontManager.App.Resources;

/// <summary>
/// Lichte, handgeschreven wrapper rond de ResX-vertalingen in dit project.
/// Bewust geen Visual Studio-gegenereerde Designer-klasse: de "PublicResXFileCodeGenerator"
/// custom tool draait alleen binnen de VS-IDE (bij het opslaan van een .resx), niet tijdens
/// `dotnet build`/CSC, en zou dus een lege/ontbrekende klasse opleveren buiten Visual Studio om.
/// De onderliggende .resx-bestanden (Strings.resx = Nederlands/standaard, Strings.en-US.resx,
/// Strings.de-DE.resx) worden door de .NET SDK automatisch als embedded/satellite resources
/// meegenomen; deze klasse ontsluit ze alleen via een ResourceManager.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager ResourceManagerInstance =
        new("FontManager.App.Resources.Strings", typeof(Strings).Assembly);

    public static ResourceManager ResourceManager => ResourceManagerInstance;
}
