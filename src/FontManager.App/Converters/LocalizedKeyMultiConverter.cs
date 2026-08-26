using System.Globalization;
using System.Windows.Data;
using FontManager.App.Localization;

namespace FontManager.App.Converters;

/// <summary>
/// Vertaalt een resx-sleutel (eerste binding) naar de bijbehorende tekst, en herevalueert
/// automatisch wanneer de taal wisselt dankzij de tweede binding op
/// <see cref="LocalizationManager.CurrentLanguage"/> (die bij taalwissel een PropertyChanged
/// uitstuurt). Nodig voor lijsten met dynamische/data-gebonden resx-sleutels — zoals de
/// categorienamen in het character-overzicht — waar de gewone <see cref="LocExtension"/>
/// (met een statische sleutel in XAML) niet volstaat.
/// </summary>
public sealed class LocalizedKeyMultiConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = values.Length > 0 ? values[0] as string : null;
        return key is null ? string.Empty : LocalizationManager.Instance[key];
    }

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
