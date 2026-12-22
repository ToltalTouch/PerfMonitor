using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PerfMonitor.Helpers;

namespace PerfMonitor.Controls;

public partial class BrandLogoControl : UserControl
{
    private static readonly Lazy<ImageSource> IntelLogo = new(() => LoadFrozen("pack://application:,,,/Assets/logo_intel.png"));
    private static readonly Lazy<ImageSource> NvidiaLogo = new(() => LoadFrozen("pack://application:,,,/Assets/logo_nvidia.png"));
    private static readonly Lazy<ImageSource> AmdDarkLogo = new(() => LoadFrozen("pack://application:,,,/Assets/logo_amd_dark.png"));
    private static readonly Lazy<ImageSource> AmdLightLogo = new(() => LoadFrozen("pack://application:,,,/Assets/logo_amd_light.png"));

    public static readonly DependencyProperty BrandProperty =
        DependencyProperty.Register(
            nameof(Brand),
            typeof(HardwareBrand),
            typeof(BrandLogoControl),
            new PropertyMetadata(HardwareBrand.Unknown, OnBrandChanged));

    public HardwareBrand Brand
    {
        get => (HardwareBrand)GetValue(BrandProperty);
        set => SetValue(BrandProperty, value);
    }

    public BrandLogoControl()
    {
        InitializeComponent();
        ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        UpdateVisual();
    }

    private void OnThemeChanged(object? sender, bool isDark)
    {
        if (Brand == HardwareBrand.Amd)
            UpdateVisual();
    }

    private static void OnBrandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is BrandLogoControl ctrl)
            ctrl.UpdateVisual();
    }

    private static ImageSource LoadFrozen(string packUri)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri(packUri, UriKind.Absolute);
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void UpdateVisual()
    {
        switch (Brand)
        {
            case HardwareBrand.Intel:
                LogoImage.Source = IntelLogo.Value;
                ToolTip = "Intel";
                Visibility = Visibility.Visible;
                break;

            case HardwareBrand.Nvidia:
                LogoImage.Source = NvidiaLogo.Value;
                ToolTip = "NVIDIA";
                Visibility = Visibility.Visible;
                break;

            case HardwareBrand.Amd:
                LogoImage.Source = ThemeManager.IsDarkActive ? AmdDarkLogo.Value : AmdLightLogo.Value;
                ToolTip = "AMD";
                Visibility = Visibility.Visible;
                break;

            default:
                LogoImage.Source = null;
                ToolTip = null;
                Visibility = Visibility.Collapsed;
                break;
        }
    }
}
