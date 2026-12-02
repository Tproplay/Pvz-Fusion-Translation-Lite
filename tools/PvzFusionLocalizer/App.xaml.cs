using System.Windows;
using PvzFusionLocalizer.Helpers;

namespace PvzFusionLocalizer;

public partial class App : Application
{
    public bool IsLightTheme { get; private set; }

    public void ApplyTheme(bool useLight)
    {
        IsLightTheme = useLight;
        var merged = Resources.MergedDictionaries;
        if (merged.Count > 0)
        {
            var themeUri = new Uri(useLight ? "Themes/LightTheme.xaml" : "Themes/DarkTheme.xaml", UriKind.Relative);
            merged[0] = new ResourceDictionary { Source = themeUri };
        }

        foreach (Window win in Windows)
        {
            WindowChromeHelper.ApplyWindowTheme(win, !useLight);
        }
    }
}
