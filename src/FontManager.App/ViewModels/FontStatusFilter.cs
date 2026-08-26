namespace FontManager.App.ViewModels;

/// <summary>
/// Filtert de fontfamilie-lijst op installatiestatus. Een familie met zowel geïnstalleerde als
/// nog niet-geïnstalleerde faces (zie <see cref="FontFamilyViewModel.IsPartiallyInstalled"/>)
/// voldoet bewust aan zowel <see cref="InstalledOnly"/> als <see cref="NotInstalledOnly"/> — hij
/// heeft immers van beide minstens één, en zou anders bij geen van beide filters zichtbaar zijn.
/// </summary>
public enum FontStatusFilter
{
    All,
    InstalledOnly,
    NotInstalledOnly
}
