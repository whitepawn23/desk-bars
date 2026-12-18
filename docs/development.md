# DeskBars developer guide

DeskBars is a Windows desktop app built with C# and .NET 10. Widgets implement [`IDeskBarsWidget`](../WidgetSdk/IDeskBarsWidget.cs) and supply their own data. DeskBars provides layout, refresh scheduling, configuration forms, tooltips, and action panels.

## Create a widget

1. Open **Widget library → Open folder** to find the running copy's `Widgets` folder. **New widget** can generate a starter file.
2. Save the following as `UtcClock.cs`. Keep one public implementation of `IDeskBarsWidget` in the file and give it a unique, stable `Id`.
3. Open a bar's **Widgets** tab and turn **UTC clock** on. Edit and save the file to see the change without restarting DeskBars.

```csharp
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Shows the current UTC time on a bar.</summary>
public sealed class UtcClockWidget : IDeskBarsWidget
{
    /// <inheritdoc/>
    public string Id => "example.utc-clock";
    /// <inheritdoc/>
    public string Name => "UTC clock";
    /// <inheritdoc/>
    public string Category => "Time";
    /// <inheritdoc/>
    public string Description => "Shows the current time in UTC.";
    /// <inheritdoc/>
    public string Tooltip => "Current UTC time.";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(DefaultSeconds: 5, MaximumSeconds: 60);
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("showSeconds", "Show seconds", "false") { Kind = WidgetSettingKind.Boolean }
    ];

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var utc = context.LocalTime.ToUniversalTime();
        var format = context.Parameter("showSeconds", false) ? "HH:mm:ss" : "HH:mm";
        var display = utc.ToString(format, CultureInfo.InvariantCulture);
        return ValueTask.FromResult(new WidgetReading(display, Detail: $"{utc:yyyy-MM-dd} · UTC"));
    }
}
```

DeskBars discovers top-level C# files in `Widgets` and compiles them locally with Roslyn while the app runs. A failed edit reports the error in the library and keeps the last working version. Removing the file unloads the widget.

## Widget files and runtime

| File | Use |
| --- | --- |
| `Name.cs` | Recommended for custom behavior. Define one public `IDeskBarsWidget` implementation in the file. |
| `Name.widget.json` | Declarative text, local clock, or local JSON-file reading without executable widget code. |
| `Name.widget.dll` | A prebuilt .NET widget assembly. Keep its managed dependencies beside it. |

Source widgets can include one helper from `Widgets/Shared` with `// deskbars:include Helper.cs` on the first line. The host uses a collectible `AssemblyLoadContext` so it can resolve widget dependencies and unload an edited widget. This is not a security sandbox: C# and DLL widgets run in process with the current user's Windows permissions. Review code before loading it.

## Widget contract

| Member | What DeskBars does |
| --- | --- |
| `Id`, `Name`, `Category`, `Description`, `Tooltip` | Uses this metadata for saved assignments, the widget library, and the default tooltip. |
| `ReadAsync(context, cancellationToken)` | Schedules one background read at a time per widget instance while it is used by a visible bar. `Refresh` defines the default interval and the bounds or choices available to the user. |
| `IsConfigurable`, `Settings` | Builds and validates a form from the declared fields. Returns typed values through `context.Parameter("key", fallback)`. |
| `MigrateSettings(settings)` | Calls this optional method before applying saved settings. Use it to migrate older keys or values. |
| [`ClickAction`](../WidgetSdk/WidgetAction.cs) | Runs on click in place of scheduled reads. Use `RunWithContextAsync` for access to settings, the progress callback for live status, and `WidgetActionResult` for the final result. |
| `IDisposable.Dispose()` | Releases widget-owned resources when the widget unloads. Implement it when needed. |

A [`WidgetReading`](../WidgetSdk/WidgetReading.cs) supplies the displayed value and can include a tooltip, a meter, trend data, or a link. The host renders that data. Pass the cancellation token to file and network calls so DeskBars can stop pending work when it unloads a widget.

Enable `ShowLinkButton` to open a reading’s HTTPS link from a dedicated external-link button.

For a changing icon, declare the PNG filenames in `IDeskBarsWidget.IconFiles`, keep those files beside the widget, and return one filename in `WidgetReading.IconFile`. The host preloads up to 16 alternatives and falls back to the widget's default `IconFile` when a reading has no matching icon.

## Configuration fields and validation

Each `WidgetSetting` defines a key, a label, a default serialized as a string, and a field kind. Use `Required` for mandatory values and specify the field-specific rules below.

| Kind | Value returned by the context | Validation |
| --- | --- | --- |
| `Text` | `string` | Trimming, `MaxLength`, and optional `Pattern`. |
| `Number` | `decimal` | `Minimum`, `Maximum`, and `Step` when defined. |
| `Range` | `decimal` | The same bounds and step rules, rendered as a slider. |
| `Boolean` | `bool` | A switch with a true or false value. |
| `DateTime` | `DateTime` | A valid local date and time. |
| `Dropdown` | `string` | A declared value from `Options`. Use one of those values as the default. |
| `Url` | `Uri` | An absolute HTTP or HTTPS URL without embedded credentials. |

The core reports validation errors in the form and rejects invalid settings on save. DeskBars stores settings as local JSON. Keep secrets in an environment variable or another secure store.

![RSS widget settings using the shared configuration form](images/widget-settings.png)

A dropdown can also provide a `WidgetSettingLookup` for choices loaded on demand. Set `DependsOn` to another field's key for a dependent list. DeskBars clears the dependent selection when the parent changes and passes that parent's saved value to the lookup when the list opens.

## Dependencies

Source widgets can use the .NET reference assemblies bundled with DeskBars and the widget SDK. To use NuGet packages, build a project that references `DesktopBars.WidgetSdk` and place its output in `Widgets` as `Name.widget.dll` with its managed dependencies.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) on Windows. Run this from the repository root in PowerShell.

```powershell
dotnet publish .\DesktopBars.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o .\dist
```

Run `dist\DesktopBars.exe` and keep the rest of the published folder alongside it.
