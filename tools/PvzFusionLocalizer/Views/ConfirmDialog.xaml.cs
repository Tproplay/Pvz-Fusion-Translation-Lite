using System.Windows;
using System.Windows.Input;

namespace PvzFusionLocalizer.Views;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string confirmText = "Confirm")
    {
        InitializeComponent();
        TitleTextBlock.Text = title;
        MessageTextBlock.Text = message;
        ConfirmButton.Content = confirmText;

        Loaded += (_, _) => CancelButton.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                e.Handled = true;
            }
        };
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;

    public static bool ConfirmDestructive(Window? owner, string title, string message, string confirmText = "Revert")
    {
        var dlg = new ConfirmDialog(title, message, confirmText);
        if (owner != null)
        {
            dlg.Owner = owner;
        }

        var mainWin = owner as MainWindow;
        mainWin?.SetModalScrim(true);
        try
        {
            return dlg.ShowDialog() == true;
        }
        finally
        {
            mainWin?.SetModalScrim(false);
        }
    }
}
