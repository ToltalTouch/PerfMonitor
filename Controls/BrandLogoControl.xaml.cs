using System.Windows;
using System.Windows.Controls;
using PerfMonitor.Helpers;

namespace PerfMonitor.Controls;

public partial class BrandLogoControl : UserControl
{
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
        UpdateVisual();
    }

    private static void OnBrandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is BrandLogoControl ctrl)
            ctrl.UpdateVisual();
    }

    private void UpdateVisual()
    {
        IntelBadge.Visibility = Brand == HardwareBrand.Intel ? Visibility.Visible : Visibility.Collapsed;
        AmdBadge.Visibility = Brand == HardwareBrand.Amd ? Visibility.Visible : Visibility.Collapsed;
        NvidiaBadge.Visibility = Brand == HardwareBrand.Nvidia ? Visibility.Visible : Visibility.Collapsed;
        Visibility = Brand == HardwareBrand.Unknown ? Visibility.Collapsed : Visibility.Visible;
    }
}
