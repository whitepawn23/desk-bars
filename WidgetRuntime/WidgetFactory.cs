using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopBars.WidgetSdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using FileStamp = (System.DateTime Modified, long Size);

namespace DesktopBars;

/// <summary>The supported widget file formats in library precedence order.</summary>
internal enum WidgetFormat { CSharp, Json, Assembly }

/// <summary>Describes a loaded widget or a source error, including the shared file it depends on.</summary>
internal sealed record LoadedFile(FileStamp Signature, string? IncludePath, FileStamp? IncludeStamp, WidgetPlugin? Plugin, string? Error);

/// <summary>Creates widget instances from C# source, compiled assemblies, or declarative JSON.</summary>
internal static class WidgetFactory
{
    /// <summary>Identifies a library entry from its filename.</summary>
    internal static WidgetFormat? FormatOf(string path)
    {
        if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) return WidgetFormat.CSharp;
        if (path.EndsWith(".widget.json", StringComparison.OrdinalIgnoreCase)) return WidgetFormat.Json;
        if (path.EndsWith(".widget.dll", StringComparison.OrdinalIgnoreCase)) return WidgetFormat.Assembly;
        return null;
    }

    /// <summary>Reads the revision of a shared source, or null when it cannot be read.</summary>
    internal static FileStamp? GetStamp(string? path)
    {
        if (path is null) return null;
        try
        {
            var file = new FileInfo(path);
            return (file.LastWriteTimeUtc, file.Length);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Loads a widget and validates its metadata before it enters the library.</summary>
    internal static LoadedFile Load(string file, FileStamp signature, WidgetFormat format)
    {
        WidgetLoadContext? context = null;
        IDeskBarsWidget? widget = null;
        string? include = null;
        FileStamp? includeStamp = null;
        try
        {
            if (format == WidgetFormat.Json) widget = FileWidget.Load(file);
            else
            {
                context = new WidgetLoadContext(file);
                var source = format == WidgetFormat.CSharp;
                if (source)
                {
                    include = WidgetCompiler.GetInclude(file);
                    includeStamp = GetStamp(include);
                }
                using var stream = source ? WidgetCompiler.Compile(file, include) : new MemoryStream(File.ReadAllBytes(file));
                var assembly = context.LoadFromStream(stream);
                widget = CreateWidget(assembly);
            }

            var id = widget.Id;
            var name = widget.Name;
            if (string.IsNullOrWhiteSpace(id) || id.Length > 80 ||
                !id.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_') ||
                string.IsNullOrWhiteSpace(name) || name.Length > 80)
                throw new InvalidDataException("Usa un identificador único y un nombre visible de hasta 80 caracteres.");

            var description = string.IsNullOrWhiteSpace(widget.Description) ? $"Muestra {name.Trim()}." : widget.Description.Trim();
            var tooltip = string.IsNullOrWhiteSpace(widget.Tooltip) ? description : widget.Tooltip.Trim();
            var category = widget.Category?.Trim();
            var presentation = widget.Presentation ?? throw new InvalidDataException("Define las vistas detallada y compacta del widget.");
            presentation.Detail.Validate();
            presentation.Compact.Validate();
            presentation.TooltipLayout?.Validate();
            var action = widget.ClickAction;
            if (widget.SettingsPerBar && (!widget.IsConfigurable || action is not null || widget.Clock is not null))
                throw new InvalidDataException("La configuración por barra requiere un widget automático configurable.");
            var info = new WidgetInfo(id, name.Trim(), string.IsNullOrEmpty(category) ? "Other" : category,
                description, tooltip, widget.Accent, file,
                WidgetConfiguration.Fields(widget, action is null && widget.Clock is null), Math.Clamp(widget.Refresh.DefaultSeconds, 1, 86400),
                LoadIcon(file, widget.IconFile), LoadReadingIcons(file, widget.IconFiles),
                widget.Clock, widget.SettingsPerBar, presentation);
            return new LoadedFile(signature, include, includeStamp, new WidgetPlugin(context, widget, info, action), null);
        }
        catch (Exception error)
        {
            WidgetPlugin.DisposeWidget(widget);
            context?.Unload();
            var detail = error is InvalidDataException ? " " + error.Message : "";
            return new LoadedFile(signature, include, includeStamp, null, $"No se pudo cargar {Path.GetFileName(file)}.{detail}");
        }
    }

    /// <summary>Preloads declared reading icons so display updates only select an existing image.</summary>
    private static IReadOnlyDictionary<string, ImageSource> LoadReadingIcons(string widgetPath, IReadOnlyList<string> filenames)
    {
        var icons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var filename in filenames.Take(16).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (LoadIcon(widgetPath, filename) is { } icon) icons.Add(filename, icon);
        }
        return icons;
    }

    /// <summary>Decodes and freezes a PNG from the widget's image folder, with support for legacy adjacent files.</summary>
    private static ImageSource? LoadIcon(string widgetPath, string? filename)
    {
        if (string.IsNullOrWhiteSpace(filename) || filename != Path.GetFileName(filename) ||
            !filename.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            var folder = Path.GetDirectoryName(widgetPath)!;
            var widgetName = Path.GetFileNameWithoutExtension(widgetPath);
            if (widgetName.EndsWith(".widget", StringComparison.OrdinalIgnoreCase))
                widgetName = widgetName[..^".widget".Length];
            var path = Path.Combine(folder, "assets", "img", widgetName, filename);
            if (!File.Exists(path))
                path = Path.Combine(folder, filename);
            using var stream = File.OpenRead(path);
            if (stream.Length > 262144)
                return null;

            var icon = new BitmapImage();
            icon.BeginInit();
            icon.CacheOption = BitmapCacheOption.OnLoad;
            icon.DecodePixelWidth = 64;
            icon.StreamSource = stream;
            icon.EndInit();
            icon.Freeze();
            return icon;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or
            FormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>Instantiates the sole public widget implementation exported by the assembly.</summary>
    private static IDeskBarsWidget CreateWidget(Assembly assembly)
    {
        var definitions = assembly.GetExportedTypes().Where(candidate =>
            candidate is { IsClass: true, IsAbstract: false } && typeof(IDeskBarsWidget).IsAssignableFrom(candidate)).ToArray();
        if (definitions.Length != 1 || Activator.CreateInstance(definitions[0]) is not IDeskBarsWidget widget)
            throw new InvalidDataException($"Define una sola clase pública que implemente {nameof(IDeskBarsWidget)}.");
        return widget;
    }

    private sealed class WidgetLoadContext(string file) : AssemblyLoadContext(isCollectible: true)
    {
        /// <summary>Resolves the shared SDK from the host or a private managed dependency beside the widget.</summary>
        protected override Assembly? Load(AssemblyName name)
        {
            var contract = typeof(IDeskBarsWidget).Assembly;
            if (name.Name == contract.GetName().Name) return contract;
            var sibling = Path.Combine(Path.GetDirectoryName(file)!, name.Name + ".dll");
            if (!File.Exists(sibling)) return null;
            using var stream = File.OpenRead(sibling);
            return LoadFromStream(stream);
        }
    }

    private static class WidgetCompiler
    {
        private static readonly Lazy<MetadataReference[]> References = new(() =>
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "WidgetCompiler");
            if (!Directory.Exists(folder))
                throw new InvalidDataException("Falta la carpeta WidgetCompiler de la aplicación.");
            var paths = Directory.EnumerateFiles(folder, "*.dll").Concat(
                [typeof(FrameworkElement).Assembly.Location, typeof(DependencyObject).Assembly.Location,
                    typeof(Visual).Assembly.Location, typeof(XamlReader).Assembly.Location]);
            return paths.Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(file => MetadataReference.CreateFromFile(file)).ToArray();
        });

        /// <summary>Reads an optional shared-source directive and validates the filename.</summary>
        internal static string? GetInclude(string file)
        {
            const string directive = "// deskbars:include ";
            CheckSourceSize(file);
            using var source = File.OpenText(file);
            var line = source.ReadLine();
            if (line?.StartsWith(directive, StringComparison.Ordinal) != true) return null;
            var name = line[directive.Length..].Trim();
            if (!name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                !name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_'))
                throw new InvalidDataException("El código incluido debe ser un archivo C# de Widgets/shared.");
            return Path.Combine(Path.GetDirectoryName(file)!, "shared", name);
        }

        /// <summary>Rejects missing or oversized widget source files.</summary>
        private static void CheckSourceSize(string file)
        {
            var info = new FileInfo(file);
            if (!info.Exists) throw new InvalidDataException($"Falta el archivo de código {info.Name}.");
            if (info.Length > 262144) throw new InvalidDataException("Usa un archivo C# de menos de 256 KB.");
        }

        /// <summary>Parses a bounded source file with the widget compiler's language version.</summary>
        private static SyntaxTree ParseSource(string file)
        {
            CheckSourceSize(file);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(file),
                CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp14),
                path: Path.GetFileName(file), encoding: Encoding.UTF8);
        }

        /// <summary>Compiles a widget and its optional shared source to a loadable assembly stream.</summary>
        internal static MemoryStream Compile(string file, string? include)
        {
            var syntax = ParseSource(file);
            var compilation = CSharpCompilation.Create("DeskBars.Widget." + Guid.NewGuid().ToString("N"),
                include is null ? [syntax] : [syntax, ParseSource(include)], References.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                    optimizationLevel: OptimizationLevel.Release, nullableContextOptions: NullableContextOptions.Enable));
            var output = new MemoryStream();
            var result = compilation.Emit(output);
            if (result.Success)
            {
                output.Position = 0;
                return output;
            }

            output.Dispose();
            var diagnostic = result.Diagnostics.First(error => error.Severity == DiagnosticSeverity.Error);
            var location = diagnostic.Location.GetLineSpan();
            var line = location.IsValid && diagnostic.Location.IsInSource ? $"{location.Path}, línea {location.StartLinePosition.Line + 1}. " : "";
            throw new InvalidDataException(line + diagnostic.GetMessage(System.Globalization.CultureInfo.GetCultureInfo("es-CO")));
        }
    }
}
