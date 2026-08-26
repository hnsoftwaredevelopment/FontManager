using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace FontManager.App.Converters;

/// <summary>
/// Toont een element (Visible) als de gebonden waarde niet null is, en verbergt het
/// (Collapsed) als de waarde wél null is. Geef als ConverterParameter de tekst "Invert" mee om
/// de logica om te draaien (Visible wanneer de waarde juist null is).
///
/// Bewust een apart type van <see cref="StringToVisibilityConverter"/> en NIET herbruikt voor
/// bv. <c>SelectedFamily</c> zelf: deze converter moet rechtstreeks op het object binden (één
/// binding-segment, bv. <c>{Binding SelectedFamily}</c>), niet op een geneste eigenschap ervan
/// zoals <c>SelectedFamily.FamilyName</c>. Bij een geneste pad-binding met een null tussenobject
/// kan WPF de conversie namelijk overslaan (de binding-waarde wordt dan nooit bijgewerkt naar de
/// "leeg"-staat), waardoor een Visibility-toggle op zo'n pad blijft hangen op zijn laatst bekende
/// stand — precies de bug die dit bestand oplost (zie §12.13-vervolg in de architectuurdocumentatie).
/// </summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isNull = value is null;
        var invert = string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase);

        var shouldShow = invert ? isNull : !isNull;
        return shouldShow ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
