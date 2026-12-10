using System.Drawing.Drawing2D;

namespace RntStudioStreamRadio.UI;

/// <summary>Medidor de modulação estéreo (L/R) horizontal, escala -60..0 dBFS, com retenção de pico.</summary>
public sealed class VuMeter : Control
{
    private const double Min = -60, Max = 0;
    private double _rmsL = Min, _rmsR = Min, _pkL = Min, _pkR = Min;
    private double _holdL = Min, _holdR = Min;
    private DateTime _holdLt, _holdRt;

    public VuMeter()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(24, 24, 28);
        Height = 70;
    }

    public void SetLevels(double pkL, double pkR, double rmsL, double rmsR)
    {
        // Queda suave (~20 dB/s a 20 atualizações/s) para leitura confortável
        _pkL = Math.Max(pkL, _pkL - 1.5);
        _pkR = Math.Max(pkR, _pkR - 1.5);
        _rmsL = rmsL; _rmsR = rmsR;
        var now = DateTime.Now;
        if (pkL >= _holdL || (now - _holdLt).TotalSeconds > 2) { _holdL = pkL; _holdLt = now; }
        if (pkR >= _holdR || (now - _holdRt).TotalSeconds > 2) { _holdR = pkR; _holdRt = now; }
        Invalidate();
    }

    public void Reset()
    {
        _rmsL = _rmsR = _pkL = _pkR = _holdL = _holdR = Min;
        Invalidate();
    }

    private float X(double db, Rectangle r) =>
        r.Left + (float)((Math.Clamp(db, Min, Max) - Min) / (Max - Min) * r.Width);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.None;
        int labelW = 18, top = 4, scaleH = 16;
        int barH = (Height - top - scaleH - 6) / 2;
        var area = new Rectangle(labelW, top, Width - labelW - 6, barH * 2 + 4);

        DrawBar(g, new Rectangle(area.Left, top, area.Width, barH), _pkL, _rmsL, _holdL);
        DrawBar(g, new Rectangle(area.Left, top + barH + 4, area.Width, barH), _pkR, _rmsR, _holdR);

        using var f = new Font("Segoe UI", 7.5f);
        using var br = new SolidBrush(Color.Gainsboro);
        g.DrawString("L", f, br, 3, top + barH / 2 - 7);
        g.DrawString("R", f, br, 3, top + barH + 4 + barH / 2 - 7);

        foreach (var db in new[] { -60, -48, -36, -24, -18, -12, -6, -3, 0 })
        {
            float x = X(db, area);
            using var pen = new Pen(Color.FromArgb(90, 90, 100));
            g.DrawLine(pen, x, area.Bottom, x, area.Bottom + 3);
            var s = db.ToString();
            var sz = g.MeasureString(s, f);
            g.DrawString(s, f, br, Math.Min(x - sz.Width / 2, Width - sz.Width), area.Bottom + 2);
        }
    }

    private void DrawBar(Graphics g, Rectangle r, double pk, double rms, double hold)
    {
        using (var bg = new SolidBrush(Color.FromArgb(45, 45, 52))) g.FillRectangle(bg, r);
        // Zonas: verde até -18, amarelo até -6, vermelho acima
        FillZone(g, r, Min, Math.Min(pk, -18), Color.FromArgb(60, 200, 90));
        if (pk > -18) FillZone(g, r, -18, Math.Min(pk, -6), Color.FromArgb(235, 200, 50));
        if (pk > -6) FillZone(g, r, -6, pk, Color.FromArgb(230, 60, 50));
        // RMS como faixa clara no centro
        float xr = X(rms, r);
        using (var rb = new SolidBrush(Color.FromArgb(110, 255, 255, 255)))
            g.FillRectangle(rb, r.Left, r.Top + r.Height / 2 - 1, xr - r.Left, 3);
        // pico retido
        float xh = X(hold, r);
        using var hp = new Pen(hold > -3 ? Color.Red : Color.White, 2);
        g.DrawLine(hp, xh, r.Top, xh, r.Bottom);
    }

    private void FillZone(Graphics g, Rectangle r, double from, double to, Color c)
    {
        if (to <= from) return;
        float x1 = X(from, r), x2 = X(to, r);
        using var b = new SolidBrush(c);
        g.FillRectangle(b, x1, r.Top, x2 - x1, r.Height);
    }
}
