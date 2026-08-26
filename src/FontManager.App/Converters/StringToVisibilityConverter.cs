using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace FontManager.App.Converters;

/// <summary>
/// Toont een element (Visible) als de gebonden string niet leeg is, en verbergt het
/// (Collapsed) als de string null of leeg is. Gebruikt voor statusregels die alleen
/// getoond moeten worden zolang er daadwerkelijk een boodschap is.
/// Geef als ConverterParameter de tekst "Invert" mee om de logica om te draaien (Visible
/// wanneer de string juist leeg/null is) — gebruikt voor een "geen selectie"-lege-staat die
/// precies het spiegelbeeld is van het detailpaneel dat een echte selectie toont.
/// </summary>
public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string;
        var isEmpty = string.IsNullOrWhiteSpace(text);
        var invert = string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase);

        var shouldShow = invert ? isEmpty : !isEmpty;
        return shouldShow ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
