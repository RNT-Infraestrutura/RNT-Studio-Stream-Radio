using System.Windows;
using System.Windows.Media;

namespace RntStudioStreamRadio.UI;

/// <summary>
/// Troca entre o tema escuro e o claro em tempo de execução.
/// A paleta é o dicionário de índice 0 em App.xaml; os estilos usam DynamicResource e se repintam sozinhos.
/// Os medidores desenhados em código (Controls.cs) leem as cores em Pal e são redesenhados aqui.
/// </summary>
internal static class Tema
{
    public const string Escuro = "escuro", Claro = "claro";

    public static string Atual { get; private set; } = Escuro;

    /// <summary>Normaliza o valor salvo: qualquer coisa diferente de "claro" vira "escuro" (padrão).</summary>
    public static string Normalizar(string? nome) =>
        string.Equals(nome?.Trim(), Claro, StringComparison.OrdinalIgnoreCase) ? Claro : Escuro;

    public static void Aplicar(string? nome)
    {
        var n = Normalizar(nome);
        var app = Application.Current;
        if (app is null) return;
        var paleta = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/UI/Paleta.{(n == Claro ? "Claro" : "Escuro")}.xaml", UriKind.Absolute),
        };
        var dicts = app.Resources.MergedDictionaries;
        if (dicts.Count > 0) dicts[0] = paleta; else dicts.Add(paleta);
        Pal.Carregar(paleta);
        Atual = n;
        foreach (Window w in app.Windows) Redesenhar(w);
    }

    /// <summary>Pede novo OnRender aos controles desenhados à mão (medidores, gráficos, faixa de quedas).</summary>
    private static void Redesenhar(DependencyObject o)
    {
        if (o is SegmentMeter or Sparkline or DropStrip or MiniMeter or ScaleBar) ((UIElement)o).InvalidateVisual();
        int n = VisualTreeHelper.GetChildrenCount(o);
        for (int i = 0; i < n; i++) Redesenhar(VisualTreeHelper.GetChild(o, i));
    }
}
