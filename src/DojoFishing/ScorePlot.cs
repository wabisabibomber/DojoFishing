using System.Windows;
using System.Windows.Media;

namespace DojoFishing;

public sealed class ScorePlot : FrameworkElement
{
    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(nameof(Background), typeof(Brush), typeof(ScorePlot), new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(ScorePlot), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(nameof(LineBrush), typeof(Brush), typeof(ScorePlot), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Background { get => (Brush)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public Brush LineBrush { get => (Brush)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }
    private readonly Queue<(double Seconds, double Score)> points = new();
    public double Threshold { get; set; } = .55;
    public void Add(double seconds, double score)
    {
        points.Enqueue((seconds, score));
        while (points.Count > 1 && points.Peek().Seconds < seconds - 15) points.Dequeue();
        InvalidateVisual();
    }
    public void Clear() { points.Clear(); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
        for (int i = 0; i <= 4; i++) dc.DrawLine(new Pen(GridBrush, .5), new Point(0, h * i / 4), new Point(w, h * i / 4));
        dc.DrawLine(new Pen(Brushes.OrangeRed, 1), new Point(0, h * (1 - Threshold)), new Point(w, h * (1 - Threshold)));
        if (points.Count < 2) return;
        double end = Math.Max(15, points.Last().Seconds);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            bool first = true;
            foreach (var item in points)
            {
                var point = new Point(w * (item.Seconds - end + 15) / 15, h * (1 - Math.Clamp(item.Score, 0, 1)));
                if (first) { context.BeginFigure(point, false, false); first = false; }
                else context.LineTo(point, true, false);
            }
        }
        dc.DrawGeometry(null, new Pen(LineBrush, 2), geometry);
    }
}
