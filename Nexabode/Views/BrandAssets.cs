using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nexabode.Services;

namespace Nexabode.Views;

// The Nexabode logo is a navy mark on a transparent background. On a dark window the navy would disappear, so a light
// version of the same mark is used there.
public static class BrandAssets
{
    public static ImageSource Logo()
    {
        var uri = new Uri(ThemeService.IsDark
            ? "pack://application:,,,/Assets/logo-dark.png"
            : "pack://application:,,,/Assets/logo.png");

        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = uri;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
