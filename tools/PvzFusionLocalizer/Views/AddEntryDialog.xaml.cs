using System.Windows;
using PvzFusionLocalizer.Helpers;

namespace PvzFusionLocalizer.Views;

public partial class AddEntryDialog : Window
{
    public string EntryKey => KeyBox.Text;
    public string EnglishReference => EnglishBox.Text;
    public string TargetText => TargetBox.Text;

    public AddEntryDialog(string tableName, bool isRegex)
    {
        InitializeComponent();
        HeadingText.Text = isRegex ? $"Add Regex Rule — {tableName}" : $"Add String Entry — {tableName}";
        SubHeadingText.Text = isRegex
            ? "Use 1-based capture groups ($1 or {1}) in the target replacement."
            : "Adds a new source Chinese key and target translation to this dictionary.";
        KeyLabel.Text = isRegex ? "Regex Pattern (Key)" : "Source Chinese Text (Key)";

        SourceInitialized += (_, _) =>
        {
            bool isDark = !(Application.Current is App app && app.IsLightTheme);
            WindowChromeHelper.ApplyWindowTheme(this, isDark);
        };
        KeyBox.Focus();
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(EntryKey))
        {
            MessageBox.Show(this, "Please enter a key or pattern.", "Missing Key",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
