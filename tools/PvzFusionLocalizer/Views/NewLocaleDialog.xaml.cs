using System.Windows;
using System.Windows.Controls;
using PvzFusionLocalizer.Helpers;

namespace PvzFusionLocalizer.Views;

public partial class NewLocaleDialog : Window
{
    public string LocaleCode => CodeBox.Text.Trim();
    public string LanguageName => NameBox.Text.Trim();
    public string NativeLanguageName => string.IsNullOrWhiteSpace(NativeNameBox.Text) ? LanguageName : NativeNameBox.Text.Trim();
    public string GameVersion => string.IsNullOrWhiteSpace(VersionBox.Text) ? "4.2" : VersionBox.Text.Trim();
    public bool SeedFromEnglish => SeedEnglishCheck.IsChecked == true;

    public NewLocaleDialog()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            bool isDark = !(Application.Current is App app && app.IsLightTheme);
            WindowChromeHelper.ApplyWindowTheme(this, isDark);
        };
        CodeBox.Focus();
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            var parts = tag.Split('|');
            if (parts.Length >= 3)
            {
                CodeBox.Text = parts[0];
                NameBox.Text = parts[1];
                NativeNameBox.Text = parts[2];
            }
        }
    }

    private void OnCreateClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(LocaleCode))
        {
            MessageBox.Show(this, "Please enter a locale code (for example: es, pt-BR, ru).",
                "Missing Locale Code", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
