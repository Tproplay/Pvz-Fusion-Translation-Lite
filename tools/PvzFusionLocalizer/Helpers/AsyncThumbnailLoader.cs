using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace PvzFusionLocalizer.Helpers;

public static class AsyncThumbnailLoader
{
    private static readonly ConcurrentDictionary<string, BitmapSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static readonly DependencyProperty ImagePathProperty =
        DependencyProperty.RegisterAttached(
            "ImagePath",
            typeof(string),
            typeof(AsyncThumbnailLoader),
            new PropertyMetadata(null, OnImagePathChanged));

    public static string? GetImagePath(DependencyObject obj) => (string?)obj.GetValue(ImagePathProperty);
    public static void SetImagePath(DependencyObject obj, string? value) => obj.SetValue(ImagePathProperty, value);

    private static void OnImagePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image) return;

        var path = e.NewValue as string;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            image.Source = null;
            return;
        }

        long ticks;
        try
        {
            ticks = File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch
        {
            image.Source = null;
            return;
        }

        var cacheKey = $"{path}|{ticks}";
        if (Cache.TryGetValue(cacheKey, out var cached))
        {
            image.Source = cached;
            return;
        }

        image.Source = null;
        Task.Run(() =>
        {
            BitmapSource? loaded = null;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.DecodePixelWidth = 40;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                loaded = bmp;
                Cache[cacheKey] = bmp;
            }
            catch
            {
                loaded = null;
            }

            if (loaded != null)
            {
                image.Dispatcher.InvokeAsync(() =>
                {
                    if (string.Equals(GetImagePath(image), path, StringComparison.OrdinalIgnoreCase))
                    {
                        image.Source = loaded;
                    }
                });
            }
        });
    }
}
