using System.Windows;

namespace PvzFusionLocalizer.Views;

public partial class NewLocaleDialog : Window
{
    public string LocaleCode => CodeBox.Text.Trim();
    public string LanguageName => NameBox.Text.Trim();
    public bool SeedFromEnglish => SeedEnglishCheck.IsChecked == true;

    public NewLocaleDialog()
    {
        InitializeComponent();
        CodeBox.Focus();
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
