using System.IO;
using Microsoft.CodeAnalysis.CSharp;

namespace DesktopBars;

/// <summary>Creates the source file requested by the New widget command.</summary>
internal static class WidgetSourceFactory
{
    /// <summary>Validates the supplied metadata and writes a compilable implementation with a stable local ID.</summary>
    internal static (string? Path, string Message) Create(string folder, string? name, string? category)
    {
        name = name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 50)
            return (null, "Ingresa un nombre de hasta 50 caracteres para el widget.");

        category = category?.Trim();
        if (category is { Length: > 50 })
            return (null, "Ingresa una categoría de hasta 50 caracteres.");

        var stem = string.Concat(name.Select(character => char.IsAsciiLetterOrDigit(character) ? character : '-')).Trim('-');
        if (stem.Length == 0) stem = "Widget";
        var id = "local." + stem.ToLowerInvariant() + "-" + Guid.NewGuid().ToString("N")[..8];
        var source = $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using DesktopBars.WidgetSdk;

            /// <summary>Provides a locally defined widget.</summary>
            public sealed class Widget : IDeskBarsWidget
            {
                /// <inheritdoc/>
                public string Id => {{SymbolDisplay.FormatLiteral(id, quote: true)}};
                /// <inheritdoc/>
                public string Name => {{SymbolDisplay.FormatLiteral(name, quote: true)}};
                /// <inheritdoc/>
                public string Category => {{SymbolDisplay.FormatLiteral(string.IsNullOrEmpty(category) ? "Other" : category, quote: true)}};

                /// <inheritdoc/>
                public WidgetPresentation Presentation { get; } = WidgetPresentation.Standard(
                    new WidgetStandardPresentation(
                        DetailBodyWidth: 120,
                        CompactHeaderWidth: 100,
                        CompactBodyWidth: 60));

                /// <inheritdoc/>
                public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ValueTask.FromResult(new WidgetReading("—"));
                }
            }
            """;

        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, id + ".cs");
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.WriteLine(source);
            return (path, $"Se creó {Path.GetFileName(path)}.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (null, "No se pudo crear el archivo de código del widget.");
        }
    }
}
