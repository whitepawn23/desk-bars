// deskbars:include NetworkRateSampler.cs
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskBars.Widgets;
using DesktopBars.WidgetSdk;

/// <summary>Measures combined throughput on active network adapters and retains separate download and upload series.</summary>
public sealed class NetworkTrafficWidget : IDeskBarsWidget
{
    private const int HistoryLength = 30;
    private readonly NetworkRateSampler sampler = new();
    private readonly Queue<(double Download, double Upload)> history = new();

    /// <inheritdoc/>
    public string Id => "network-traffic";
    /// <inheritdoc/>
    public string Name => "Tráfico de red";
    /// <inheritdoc/>
    public string Category => "Network";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Muestra el tráfico total de red y el historial de descarga y subida por separado.";
    /// <inheritdoc/>
    public string Tooltip => "Tráfico actual de la red.";
    /// <inheritdoc/>
    public string Accent => "#65C9F1";
    /// <inheritdoc/>
    public WidgetPresentation Presentation
    {
        get
        {
            var standard = WidgetPresentation.Standard(new(DetailBodyWidth: 202,
                CompactHeaderWidth: 96, CompactBodyWidth: 125)
            {
                DetailHeaderWidth = 148,
                DetailReadout = new(20),
                CompactReadout = new(16),
                CompactBodyAnchor = WidgetAnchor.MiddleRight,
                DetailIndicators = [],
                CompactIndicators = []
            });
            return standard with
            {
                Detail = standard.Detail with
                {
                    Body = new(202, WidgetAnchor.MiddleLeft, CreateDetailBody)
                }
            };
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (download, upload) = await sampler.ReadAsync(cancellationToken).ConfigureAwait(false);
        var available = download.HasValue && upload.HasValue;
        if (available)
        {
            if (history.Count == HistoryLength) history.Dequeue();
            history.Enqueue((download.GetValueOrDefault(), upload.GetValueOrDefault()));
        }

        var downloads = history.Select(sample => sample.Download).ToArray();
        var uploads = history.Select(sample => sample.Upload).ToArray();
        var combined = Rate(download + upload);
        var detail = $"Tráfico total: {combined}\nDescarga: {Rate(download)}\nSubida: {Rate(upload)}";
        if (downloads.Length > 0)
            detail += $"\nPico de descarga (últimas {downloads.Length} mediciones): {Rate(downloads.Max())}" +
                $"\nPico de subida (últimas {uploads.Length} mediciones): {Rate(uploads.Max())}";

        return new WidgetReading(combined, Detail: detail)
        {
            Trends =
            [
                new WidgetTrend("Descarga", Accent, downloads),
                new WidgetTrend("Subida", "#FA8180", uploads)
            ]
        };
    }

    /// <summary>Formats bytes per second using the most readable binary throughput unit.</summary>
    private static string Rate(double? bytes) => bytes switch
    {
        >= 1048576 => (bytes.Value / 1048576).ToString("0.##", CultureInfo.InvariantCulture) + " MiB/s",
        >= 1024 => (bytes.Value / 1024).ToString("0.##", CultureInfo.InvariantCulture) + " KiB/s",
        double value => value.ToString("0", CultureInfo.InvariantCulture) + " B/s",
        _ => "—"
    };

    /// <summary>Places the combined-rate chart beside a compact legend for its download and upload series.</summary>
    private static FrameworkElement CreateDetailBody(IWidgetRenderContext context)
    {
        var body = new Grid { VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var readout = WidgetVisuals.Readout(context, new(20));
        readout.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(readout, 0);
        Grid.SetRow(readout, 0);
        body.Children.Add(readout);

        var legend = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        legend.Children.Add(CreateLegendItem("Descarga", "#65C9F1"));
        legend.Children.Add(CreateLegendItem("Subida", "#FA8180"));
        Grid.SetColumn(legend, 1);
        Grid.SetRow(legend, 0);
        body.Children.Add(legend);

        var chart = WidgetVisuals.Trend(context);
        Grid.SetRow(chart, 1);
        Grid.SetColumnSpan(chart, 2);
        body.Children.Add(chart);
        return body;
    }

    /// <summary>Creates one legend row with a colored line swatch and its series label.</summary>
    private static FrameworkElement CreateLegendItem(string label, string color)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 1, 0, 1)
        };
        row.Children.Add(new Border
        {
            Width = 10,
            Height = 2,
            Background = (Brush)new BrushConverter().ConvertFromString(color)!,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 9,
            Foreground = new SolidColorBrush(Color.FromRgb(181, 190, 205)),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Left,
            TextWrapping = TextWrapping.NoWrap
        });
        return row;
    }
}
