using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Vyron.Desktop.Controls;

/// <summary>
/// Lightweight time-series chart (area + line) drawn with a few shapes. Avoids heavyweight charting
/// libraries so the dashboard stays cheap to render and keeps idle memory low.
/// </summary>
public sealed class LineChart : UserControl
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(LineChart), new PropertyMetadata(null, (d, _) => ((LineChart)d).Redraw()));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(LineChart), new PropertyMetadata(100d, (d, _) => ((LineChart)d).Redraw()));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(LineChart), new PropertyMetadata(null, (d, _) => ((LineChart)d).ApplyBrushes()));

    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(
        nameof(Capacity), typeof(int), typeof(LineChart), new PropertyMetadata(150, (d, _) => ((LineChart)d).Redraw()));

    private readonly Canvas _canvas = new();
    private readonly Polyline _line = new() { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
    private readonly Microsoft.UI.Xaml.Shapes.Path _area = new() { Opacity = 0.18 };
    private readonly Line[] _grid = [new(), new(), new()];

    public LineChart()
    {
        foreach (var line in _grid)
        {
            line.StrokeThickness = 1;
            line.StrokeDashArray = [2, 4];
            _canvas.Children.Add(line);
        }
        _canvas.Children.Add(_area);
        _canvas.Children.Add(_line);
        Content = _canvas;
        SizeChanged += (_, _) => Redraw();
        ActualThemeChanged += (_, _) => ApplyBrushes();
        Loaded += (_, _) => ApplyBrushes();
    }

    public IReadOnlyList<double>? Values
    {
        get => (IReadOnlyList<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public int Capacity
    {
        get => (int)GetValue(CapacityProperty);
        set => SetValue(CapacityProperty, value);
    }

    private void ApplyBrushes()
    {
        var stroke = Stroke ?? (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        _line.Stroke = stroke;
        _area.Fill = stroke;
        // Neutral translucent grid lines read well on both light and dark themes.
        var gridBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(0x38, 0x80, 0x80, 0x80));
        foreach (var line in _grid)
        {
            line.Stroke = gridBrush;
        }
    }

    private void Redraw()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        for (var i = 0; i < _grid.Length; i++)
        {
            var y = height * (i + 1) / (_grid.Length + 1);
            _grid[i].X1 = 0;
            _grid[i].X2 = width;
            _grid[i].Y1 = y;
            _grid[i].Y2 = y;
        }

        var values = Values;
        var points = new PointCollection();
        if (values is null || values.Count < 2)
        {
            _line.Points = points;
            _area.Data = null;
            return;
        }

        var max = Maximum > 0 ? Maximum : Math.Max(1, values.Max());
        var capacity = Math.Max(Capacity, values.Count);
        var step = width / (capacity - 1);
        var offset = (capacity - values.Count) * step;
        for (var i = 0; i < values.Count; i++)
        {
            var v = Math.Clamp(values[i] / max, 0, 1);
            points.Add(new Point(offset + i * step, height - (v * (height - 2)) - 1));
        }
        _line.Points = points;

        var figure = new PathFigure { StartPoint = new Point(points[0].X, height), IsClosed = true };
        var segment = new PolyLineSegment();
        foreach (var p in points)
        {
            segment.Points.Add(p);
        }
        segment.Points.Add(new Point(points[^1].X, height));
        figure.Segments.Add(segment);
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        _area.Data = geometry;
    }
}
