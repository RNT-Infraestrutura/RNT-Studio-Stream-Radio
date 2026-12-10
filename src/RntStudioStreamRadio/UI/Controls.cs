using System.Windows;
using System.Windows.Media;

namespace RntStudioStreamRadio.UI;

internal static class Pal
{
    public static SolidColorBrush B(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    // Zonas do medidor: as mesmas cores nos dois temas (são preenchimentos, não texto).
    public static readonly SolidColorBrush Green = B(255, 0x2F, 0xD2, 0x7A);
    public static readonly SolidColorBrush GreenDim = B(82, 0x2F, 0xD2, 0x7A);
    public static readonly SolidColorBrush Amber = B(255, 0xF5, 0xB5, 0x3D);
    public static readonly SolidColorBrush AmberDim = B(82, 0xF5, 0xB5, 0x3D);
    public static readonly SolidColorBrush Red = B(255, 0xF0, 0x52, 0x4A);
    public static readonly SolidColorBrush RedDim = B(90, 0xF0, 0x52, 0x4A);
    public static readonly SolidColorBrush StripOk = B(72, 0x2F, 0xD2, 0x7A);

    // Dependem do fundo: lidas da paleta ativa por Carregar (chamado em Tema.Aplicar).
    public static SolidColorBrush Off { get; private set; } = B(255, 0x1B, 0x1D, 0x22);
    public static SolidColorBrush Hold { get; private set; } = B(255, 0xF4, 0xF6, 0xF8);
    public static SolidColorBrush Faint { get; private set; } = B(255, 0x5B, 0x60, 0x69);
    public static SolidColorBrush StripEmpty { get; private set; } = B(255, 0x1D, 0x20, 0x24);

    public static void Carregar(ResourceDictionary paleta)
    {
        SolidColorBrush Ler(string chave, SolidColorBrush atual)
        {
            if (paleta[chave] is not Color c) return atual;
            var b = new SolidColorBrush(c); b.Freeze(); return b;
        }
        Off = Ler("C.MeterOff", Off);
        Hold = Ler("C.MeterHold", Hold);
        Faint = Ler("C.Faint", Faint);
        StripEmpty = Ler("C.StripEmpty", StripEmpty);
    }
}

/// <summary>
/// Medidor de um canal em 60 segmentos de 1 dB (-60..0 dBFS).
/// Aceso = até o RMS; meio-tom = do RMS até o pico; segmento claro = pico retido (2 s).
/// Zonas: verde ≤ -18, âmbar ≤ -6, vermelho acima.
/// </summary>
public sealed class SegmentMeter : FrameworkElement
{
    private const int N = 60;
    private double _rms = -99, _pk = -99, _hold = -99;
    private DateTime _holdT;

    public double Peak => _pk;

    public SegmentMeter() { SnapsToDevicePixels = true; Height = 12; }

    public void Set(double peak, double rms)
    {
        _pk = Math.Max(peak, _pk - 1.2);           // queda suave do pico (~24 dB/s a 20 Hz)
        _rms = rms;
        var now = DateTime.Now;
        if (_pk >= _hold || (now - _holdT).TotalSeconds > 2) { _hold = _pk; _holdT = now; }
        InvalidateVisual();
    }

    public void Reset() { _rms = _pk = _hold = -99; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, gap = 2;
        if (w <= 0) return;
        double sw = (w - gap * (N - 1)) / N;
        int holdIdx = _hold > -59 ? Math.Clamp((int)Math.Round(_hold + 60) - 1, 0, N - 1) : -1;
        for (int i = 0; i < N; i++)
        {
            double top = -60 + i + 1;
            int zone = top <= -18 ? 0 : top <= -6 ? 1 : 2;
            Brush b;
            if (i == holdIdx) b = zone == 2 ? Pal.Red : Pal.Hold;
            else if (top <= _rms + .5) b = zone == 0 ? Pal.Green : zone == 1 ? Pal.Amber : Pal.Red;
            else if (top <= _pk + .5) b = zone == 0 ? Pal.GreenDim : zone == 1 ? Pal.AmberDim : Pal.RedDim;
            else b = Pal.Off;
            dc.DrawRoundedRectangle(b, null, new Rect(i * (sw + gap), 0, sw, h), 2, 2);
        }
    }
}

/// <summary>Minigráfico de linha com preenchimento em degradê (histórico de bitrate/ping).</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Color), typeof(Sparkline),
        new FrameworkPropertyMetadata(Color.FromRgb(0x2F, 0xD2, 0x7A), FrameworkPropertyMetadataOptions.AffectsRender));
    public Color Stroke { get => (Color)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public double Min { get; set; }
    public double Max { get; set; } = 100;
    private readonly List<double> _data = new();
    private const int Cap = 60;

    public void Push(double v) { _data.Add(v); if (_data.Count > Cap) _data.RemoveAt(0); InvalidateVisual(); }
    public void Clear() { _data.Clear(); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || _data.Count < 2) return;
        double X(int i) => (i + Cap - _data.Count) / (double)(Cap - 1) * w;   // preenche da direita para a esquerda
        double Y(double v) => h - 4 - (Math.Clamp(v, Min, Max) - Min) / (Max - Min) * (h - 10);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(new Point(X(0), Y(_data[0])), false, false);
            for (int i = 1; i < _data.Count; i++) g.LineTo(new Point(X(i), Y(_data[i])), true, true);
        }
        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(X(0), h), true, true);
            for (int i = 0; i < _data.Count; i++) g.LineTo(new Point(X(i), Y(_data[i])), true, true);
            g.LineTo(new Point(X(_data.Count - 1), h), true, true);
        }
        var fill = new LinearGradientBrush(Color.FromArgb(56, Stroke.R, Stroke.G, Stroke.B), Color.FromArgb(0, Stroke.R, Stroke.G, Stroke.B), 90);
        dc.DrawGeometry(fill, null, area);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(217, Stroke.R, Stroke.G, Stroke.B)), 1.5) { LineJoin = PenLineJoin.Round }, line);
    }
}

/// <summary>Faixa das últimas 24 h em 48 blocos de 30 min: vazio (sem sessão), verde (transmitindo) e âmbar (queda).</summary>
public sealed class DropStrip : FrameworkElement
{
    private DateTime? _inicio;
    private IReadOnlyList<DateTime> _quedas = Array.Empty<DateTime>();

    public DropStrip() { Height = 8; SnapsToDevicePixels = true; }

    public void Set(DateTime? inicioSessao, IReadOnlyList<DateTime> quedas)
    {
        _inicio = inicioSessao;
        _quedas = quedas.ToArray();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        const int n = 48;
        double w = ActualWidth, h = ActualHeight, gap = 2;
        if (w <= 0) return;
        double sw = (w - gap * (n - 1)) / n;
        var agora = DateTime.Now;
        var t0 = agora.AddHours(-24);
        for (int i = 0; i < n; i++)
        {
            var a = t0.AddMinutes(i * 30);
            var b = a.AddMinutes(30);
            Brush br = Pal.StripEmpty;
            if (_inicio is { } ini && b > ini) br = Pal.StripOk;
            if (_quedas.Any(q => q >= a && q < b)) br = Pal.Amber;
            dc.DrawRoundedRectangle(br, null, new Rect(i * (sw + gap), 0, sw, h), 1.5, 1.5);
        }
    }
}

/// <summary>Minimedidor de 6 barras ao lado do dispositivo de áudio (mostra se há sinal).</summary>
public sealed class MiniMeter : FrameworkElement
{
    private int _lit;
    public MiniMeter() { Width = 28; Height = 14; }

    /// <summary>Nível em dBFS; -99 apaga.</summary>
    public void Set(double db)
    {
        int lit = db <= -60 ? 0 : Math.Clamp((int)Math.Round((db + 54) / 9), 0, 6);
        if (lit != _lit) { _lit = lit; InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        for (int i = 0; i < 6; i++)
        {
            double bh = 4 + i * 2;
            dc.DrawRoundedRectangle(i < _lit ? Pal.Green : Pal.StripEmpty, null, new Rect(i * 5, Height - bh, 3, bh), 1, 1);
        }
    }
}

/// <summary>Régua em dBFS alinhada ao SegmentMeter (-60..0).</summary>
public sealed class ScaleBar : FrameworkElement
{
    private static readonly int[] Marks = { -60, -48, -36, -24, -18, -12, -6, -3, 0 };
    private static readonly Typeface Face = new("Segoe UI");
    public ScaleBar() { Height = 14; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        if (w <= 0) return;
        var dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var db in Marks)
        {
            var txt = db == 0 ? "0" : "−" + Math.Abs(db);
            var ft = new FormattedText(txt, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, Pal.Faint, dip);
            double x = (db + 60) / 60.0 * w;
            x = db == -60 ? x : db == 0 ? x - ft.Width : x - ft.Width / 2;
            dc.DrawText(ft, new Point(x, 1));
        }
    }
}
