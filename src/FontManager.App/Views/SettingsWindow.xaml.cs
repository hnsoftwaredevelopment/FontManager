using System.Windows;

namespace FontManager.App.Views;

/// <summary>Projectbeheerscherm (zie §12.23) — triviale code-behind, alle logica zit in <see cref="ViewModels.MainViewModel"/>.</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
