namespace FontManager.Core.Settings;

/// <summary>
/// Laadt en bewaart de applicatie-instellingen.
/// </summary>
public interface ISettingsService
{
    AppSettings Current { get; }

    Task LoadAsync();

    Task SaveAsync();
}
