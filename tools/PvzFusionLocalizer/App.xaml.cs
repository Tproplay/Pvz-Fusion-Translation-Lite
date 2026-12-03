using System.Windows;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Services;
using PvzFusionLocalizer.Views;

namespace PvzFusionLocalizer;

public partial class App : Application
{
    public bool IsLightTheme { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Any(a => a.Equals("--mcp", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            string? repo = null;
            for (int i = 0; i < e.Args.Length - 1; i++)
            {
                if (e.Args[i].Equals("--repo", StringComparison.OrdinalIgnoreCase))
                {
                    repo = e.Args[i + 1];
                    break;
                }
            }
            int code = await McpServer.RunAsync(repo);
            Shutdown(code);
            return;
        }

        base.OnStartup(e);
        bool debugMode = e.Args.Any(a => a.Equals("--debug", StringComparison.OrdinalIgnoreCase));
#if DEBUG
        debugMode = true;
#endif
        var mainWindow = new MainWindow(debugMode);
        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                var logDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PvzFusionLocalizer");
                System.IO.Directory.CreateDirectory(logDir);
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(logDir, "crash.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {args.Exception}\n\n");
            }
            catch { }

            if (mainWindow.DataContext is ViewModels.MainViewModel vm)
            {
                vm.LogDebug("UnhandledException", args.Exception.ToString());
            }
        };
        mainWindow.Show();
    }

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
