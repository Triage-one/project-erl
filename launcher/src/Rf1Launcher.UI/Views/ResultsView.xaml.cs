using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Rf1Launcher.Core.Results;
using Rf1Launcher.UI.ViewModels;

namespace Rf1Launcher.UI.Views;

public sealed class ResultsBindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data),
        typeof(object),
        typeof(ResultsBindingProxy),
        new UIPropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new ResultsBindingProxy();
}

public partial class ResultsView : UserControl
{
    private static readonly Color[] SeriesPalette =
    [
        Color.FromRgb(242, 101, 34),  // F1 Orange
        Color.FromRgb(79, 195, 247),  // Sky Blue
        Color.FromRgb(129, 199, 132), // Green
        Color.FromRgb(255, 213, 79),  // Gold
        Color.FromRgb(206, 147, 216), // Purple
        Color.FromRgb(239, 83, 80),   // Red
        Color.FromRgb(77, 208, 225),  // Cyan
        Color.FromRgb(255, 167, 38),  // Amber
        Color.FromRgb(161, 136, 127), // Bronze
        Color.FromRgb(144, 164, 174)  // Slate
    ];

    private ResultsViewModel? _subscribedVm;

    public ResultsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => RedrawCharts();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _subscribedVm = e.NewValue as ResultsViewModel;
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged += OnViewModelPropertyChanged;
        }

        RedrawCharts();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ResultsViewModel.ChartData)
            or nameof(ResultsViewModel.NoLapPositionDataText)
            or nameof(ResultsViewModel.NoLapGapDataText))
        {
            RedrawCharts();
        }
    }

    private void ChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RedrawCharts();
    }

    private void RedrawCharts()
    {
        var dataset = _subscribedVm?.ChartData;
        var emptyPosMsg = string.IsNullOrWhiteSpace(_subscribedVm?.NoLapPositionDataText)
            ? "No lap position data available."
            : _subscribedVm!.NoLapPositionDataText;
        var emptyGapMsg = string.IsNullOrWhiteSpace(_subscribedVm?.NoLapGapDataText)
            ? "No elapsed time gap data available."
            : _subscribedVm!.NoLapGapDataText;

        DrawPositionChart(PositionChartCanvas, dataset, emptyPosMsg);
        DrawGapChart(GapChartCanvas, dataset, emptyGapMsg);
    }

    private static void DrawPositionChart(Canvas canvas, RaceChartDataset? dataset, string emptyMessage)
    {
        canvas.Children.Clear();
        var width = canvas.ActualWidth;
        var height = canvas.ActualHeight;
        if (width < 60 || height < 60 || dataset is null || dataset.MaxLap <= 0 || dataset.Series.Count == 0)
        {
            DrawEmptyMessage(canvas, emptyMessage);
            return;
        }

        const double leftPad = 38;
        const double rightPad = 148;
        const double topPad = 12;
        const double bottomPad = 24;
        var plotW = Math.Max(40, width - leftPad - rightPad);
        var plotH = Math.Max(20, height - topPad - bottomPad);

        var maxPos = Math.Max(2, dataset.MaxPosition);
        var maxLap = Math.Max(1, dataset.MaxLap);

        DrawAxesAndGrid(canvas, leftPad, topPad, plotW, plotH, maxLap,
            yMinLabel: "P1",
            yMidLabel: $"P{Math.Max(1, (maxPos + 1) / 2)}",
            yMaxLabel: $"P{maxPos}");

        for (var i = 0; i < dataset.Series.Count; i++)
        {
            var series = dataset.Series[i];
            if (series.PositionPoints.Count == 0)
            {
                continue;
            }

            var brush = new SolidColorBrush(SeriesPalette[i % SeriesPalette.Length]);
            var polyline = new Polyline
            {
                Stroke = brush,
                StrokeThickness = i < 3 ? 2.2 : 1.4,
                ToolTip = $"{series.DriverName} (P{series.FinalPosition})"
            };

            foreach (var pt in series.PositionPoints)
            {
                var x = leftPad + (maxLap == 1 ? plotW / 2 : (pt.LapNumber - 1) / (double)(maxLap - 1) * plotW);
                var y = topPad + (pt.Value - 1) / (double)(maxPos - 1) * plotH;
                polyline.Points.Add(new Point(x, y));
            }

            canvas.Children.Add(polyline);
        }

        DrawLegend(canvas, dataset, leftPad + plotW + 12, topPad, plotH);
    }

    private static void DrawGapChart(Canvas canvas, RaceChartDataset? dataset, string emptyMessage)
    {
        canvas.Children.Clear();
        var width = canvas.ActualWidth;
        var height = canvas.ActualHeight;
        if (width < 60 || height < 60 || dataset is null || dataset.MaxLap <= 0 || dataset.Series.Count == 0)
        {
            DrawEmptyMessage(canvas, emptyMessage);
            return;
        }

        const double leftPad = 48;
        const double rightPad = 148;
        const double topPad = 12;
        const double bottomPad = 24;
        var plotW = Math.Max(40, width - leftPad - rightPad);
        var plotH = Math.Max(20, height - topPad - bottomPad);

        var maxGap = Math.Max(1.0, dataset.MaxGapSeconds);
        var maxLap = Math.Max(1, dataset.MaxLap);

        DrawAxesAndGrid(canvas, leftPad, topPad, plotW, plotH, maxLap,
            yMinLabel: "0s",
            yMidLabel: $"{(maxGap / 2.0).ToString("0.0", CultureInfo.InvariantCulture)}s",
            yMaxLabel: $"{maxGap.ToString("0.0", CultureInfo.InvariantCulture)}s");

        for (var i = 0; i < dataset.Series.Count; i++)
        {
            var series = dataset.Series[i];
            if (series.GapPoints.Count == 0)
            {
                continue;
            }

            var brush = new SolidColorBrush(SeriesPalette[i % SeriesPalette.Length]);
            var polyline = new Polyline
            {
                Stroke = brush,
                StrokeThickness = i < 3 ? 2.2 : 1.4,
                ToolTip = $"{series.DriverName} (P{series.FinalPosition})"
            };

            foreach (var pt in series.GapPoints)
            {
                var x = leftPad + (maxLap == 1 ? plotW / 2 : (pt.LapNumber - 1) / (double)(maxLap - 1) * plotW);
                var y = topPad + (pt.Value / maxGap) * plotH;
                polyline.Points.Add(new Point(x, y));
            }

            canvas.Children.Add(polyline);
        }

        DrawLegend(canvas, dataset, leftPad + plotW + 12, topPad, plotH);
    }

    private static void DrawLegend(Canvas canvas, RaceChartDataset dataset, double x, double topPad, double plotH)
    {
        var maxItems = Math.Min(dataset.Series.Count, Math.Max(1, (int)(plotH / 16)));
        for (var i = 0; i < maxItems; i++)
        {
            var s = dataset.Series[i];
            var y = topPad + i * 16;
            var swatch = new Rectangle
            {
                Width = 10,
                Height = 3,
                Fill = new SolidColorBrush(SeriesPalette[i % SeriesPalette.Length])
            };
            Canvas.SetLeft(swatch, x);
            Canvas.SetTop(swatch, y + 5);
            canvas.Children.Add(swatch);

            var name = s.DriverName.Length > 15 ? s.DriverName[..14] + "…" : s.DriverName;
            var lbl = new TextBlock
            {
                Text = $"P{s.FinalPosition} {name}",
                Foreground = new SolidColorBrush(Color.FromRgb(185, 192, 204)),
                FontSize = 10,
                FontFamily = new FontFamily("Consolas")
            };
            Canvas.SetLeft(lbl, x + 14);
            Canvas.SetTop(lbl, y);
            canvas.Children.Add(lbl);
        }
    }

    private static void DrawAxesAndGrid(
        Canvas canvas,
        double leftPad,
        double topPad,
        double plotW,
        double plotH,
        int maxLap,
        string yMinLabel,
        string yMidLabel,
        string yMaxLabel)
    {
        var gridBrush = new SolidColorBrush(Color.FromRgb(56, 61, 70));
        var axisBrush = new SolidColorBrush(Color.FromRgb(140, 148, 160));

        for (var step = 0; step <= 2; step++)
        {
            var y = topPad + (step / 2.0) * plotH;
            var line = new Line
            {
                X1 = leftPad,
                X2 = leftPad + plotW,
                Y1 = y,
                Y2 = y,
                Stroke = gridBrush,
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 3, 3 }
            };
            canvas.Children.Add(line);

            var labelText = step == 0 ? yMinLabel : (step == 1 ? yMidLabel : yMaxLabel);
            var lbl = new TextBlock
            {
                Text = labelText,
                Foreground = axisBrush,
                FontSize = 10,
                FontFamily = new FontFamily("Consolas")
            };
            Canvas.SetLeft(lbl, 4);
            Canvas.SetTop(lbl, y - 7);
            canvas.Children.Add(lbl);
        }

        // X-axis lap labels
        var startLbl = new TextBlock
        {
            Text = "L1",
            Foreground = axisBrush,
            FontSize = 10,
            FontFamily = new FontFamily("Consolas")
        };
        Canvas.SetLeft(startLbl, leftPad);
        Canvas.SetTop(startLbl, topPad + plotH + 4);
        canvas.Children.Add(startLbl);

        if (maxLap > 1)
        {
            var endLbl = new TextBlock
            {
                Text = $"L{maxLap}",
                Foreground = axisBrush,
                FontSize = 10,
                FontFamily = new FontFamily("Consolas")
            };
            Canvas.SetLeft(endLbl, Math.Max(leftPad + 20, leftPad + plotW - 24));
            Canvas.SetTop(endLbl, topPad + plotH + 4);
            canvas.Children.Add(endLbl);
        }
    }

    private static void DrawEmptyMessage(Canvas canvas, string message)
    {
        var lbl = new TextBlock
        {
            Text = message,
            Foreground = new SolidColorBrush(Color.FromRgb(140, 148, 160)),
            FontSize = 12
        };
        Canvas.SetLeft(lbl, 14);
        Canvas.SetTop(lbl, 14);
        canvas.Children.Add(lbl);
    }
}
