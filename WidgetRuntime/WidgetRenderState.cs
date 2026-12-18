using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Publishes immutable readings to WPF content factories without exposing catalog internals.</summary>
internal sealed class WidgetRenderState(string name, string accent, WidgetPresentationMode mode,
    WidgetReading reading, ImageSource? icon) : IWidgetRenderContext
{
    private WidgetReading reading = reading;
    private ImageSource? icon = icon;
    private bool isLoading;

    /// <inheritdoc/>
    public string WidgetName { get; } = name;
    /// <inheritdoc/>
    public string Heading => string.IsNullOrWhiteSpace(Reading.Title) ? WidgetName : Reading.Title!;
    /// <inheritdoc/>
    public string Accent { get; } = accent;
    /// <inheritdoc/>
    public WidgetPresentationMode Mode { get; } = mode;
    /// <inheritdoc/>
    public WidgetReading Reading
    {
        get => reading;
        private set => Set(ref reading, value);
    }
    /// <inheritdoc/>
    public ImageSource? Icon
    {
        get => icon;
        private set => Set(ref icon, value);
    }
    /// <inheritdoc/>
    public bool IsLoading
    {
        get => isLoading;
        private set => Set(ref isLoading, value);
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Publishes a reading, loading state, and reading-selected icon on the UI thread.</summary>
    internal void Update(WidgetReading next, bool loading, ImageSource? nextIcon)
    {
        Reading = next;
        IsLoading = loading;
        Icon = nextIcon;
        OnPropertyChanged(nameof(Heading));
    }

    /// <summary>Raises change notifications for a single host-owned render property.</summary>
    private void Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(property);
    }

    /// <summary>Notifies WPF region content that host render state changed.</summary>
    private void OnPropertyChanged(string? property) => PropertyChanged?.Invoke(this, new(property));
}
