using System.Windows;
using System.Windows.Media;

namespace RntStudioStreamRadio.UI;

/// <summary>Propriedades anexadas usadas pelos templates do tema (cantos e cor do hover).</summary>
public static class Ui
{
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.RegisterAttached(
        "CornerRadius", typeof(CornerRadius), typeof(Ui), new FrameworkPropertyMetadata(new CornerRadius(10)));
    public static CornerRadius GetCornerRadius(DependencyObject o) => (CornerRadius)o.GetValue(CornerRadiusProperty);
    public static void SetCornerRadius(DependencyObject o, CornerRadius v) => o.SetValue(CornerRadiusProperty, v);

    public static readonly DependencyProperty HoverBrushProperty = DependencyProperty.RegisterAttached(
        "HoverBrush", typeof(Brush), typeof(Ui), new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(0x0F, 255, 255, 255))));
    public static Brush GetHoverBrush(DependencyObject o) => (Brush)o.GetValue(HoverBrushProperty);
    public static void SetHoverBrush(DependencyObject o, Brush v) => o.SetValue(HoverBrushProperty, v);

    /// <summary>Recorta o conteúdo com cantos arredondados (o Border do WPF não recorta os filhos).</summary>
    public static readonly DependencyProperty ClipRadiusProperty = DependencyProperty.RegisterAttached(
        "ClipRadius", typeof(double), typeof(Ui), new PropertyMetadata(0.0, OnClipRadius));
    public static double GetClipRadius(DependencyObject o) => (double)o.GetValue(ClipRadiusProperty);
    public static void SetClipRadius(DependencyObject o, double v) => o.SetValue(ClipRadiusProperty, v);

    private static void OnClipRadius(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        void Apply() => fe.Clip = new RectangleGeometry(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight), (double)e.NewValue, (double)e.NewValue);
        fe.SizeChanged += (_, _) => Apply();
        Apply();
    }
}
