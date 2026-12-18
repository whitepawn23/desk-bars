# DeskBars developer guide

DeskBars is a Windows desktop app built with C# and .NET 10. Widgets implement [`IDeskBarsWidget`](../WidgetSdk/IDeskBarsWidget.cs) and supply their own data. DeskBars provides layout, refresh scheduling, configuration forms, tooltips, and action panels.

The Windows host draws native bars in WPF. The dashboard runs HTML, CSS and JavaScript in WebView2. A typical widget needs neither UI framework. It returns data to the host.

## Show a number from an existing report

Suppose your store exports a count of orders awaiting dispatch. You can try this with two local files before connecting a real export. Open **Widget library → Open folder** and save both files there as UTF-8.

**Orders.widget.json** defines the widget.

```json
{
  "id": "shop.pending",
  "name": "Orders",
  "category": "Operations",
  "description": "Orders waiting for dispatch.",
  "source": { "type": "file", "path": "orders.json" }
}
```

**orders.json** contains the reading. Your export process only needs to replace this file.

```json
{ "value": "12 pending", "detail": "8 standard, 4 express" }
```

Turn on **Orders** in a bar's **Widgets** tab. Hover over **12 pending** to see the breakdown. Change the value to **0 pending** and save. The bar should update on the next read. If the file is missing, DeskBars shows a dash instead of zero.

Use a plain JSON filename in the same folder. Both files must be local, at most 65,536 bytes each, and cannot be reparse points. Include an export timestamp in `detail` if stale counts matter. For a direct API connection, use C#.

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
    public WidgetRefresh Refresh => new(DefaultSeconds: 1, MaximumSeconds: 60);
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

**Check the result.** Open the gear beside **UTC clock** in the library, enable **Show seconds** and save. With the refresh interval at one second, the bar should change from `14:05` to a ticking value like `14:05:07`. Hover to see the UTC date.

## Work with a coding agent

Give the agent access to this repository, the provider's API documentation and a sanitized sample response. Adapt this request to your own data.

> Read docs/development.md, WidgetSdk/IDeskBarsWidget.cs and WidgetSdk/WidgetReading.cs. Use Widgets/Rss.cs as a reference. Write a single SupportQueue.cs widget with ID support.queue that reads our documented ticket endpoint every five minutes. Count open tickets across all pages. Show the count on the bar and the age of the oldest open ticket in the tooltip. Read the API key from the DESKBARS_SUPPORT_TOKEN environment variable. Never display the key or customer details. Respect cancellation, timeouts and rate limits. Ask for missing API details instead of guessing. Return the source for review and explain how to check it with the sample response.

Review the endpoint, credentials and file access before copying the source into the running app. Check a known count, an empty queue, a missing token and an offline request. Only a successful empty result should show zero. Try both **Compact** and **Detailed** and confirm that a slow request leaves other widgets responsive.

## Widget files and runtime

| File | Use |
| --- | --- |
| `Name.cs` | Recommended for custom behavior. Define one public `IDeskBarsWidget` implementation in the file. |
| `Name.widget.json` | Declarative text, local clock, or local JSON-file reading without executable widget code. |
| `Name.widget.dll` | A prebuilt .NET widget assembly. Keep its managed dependencies beside it. |

Source widgets can include one helper from `Widgets/Shared` with `// deskbars:include Helper.cs` on the first line. The host uses a collectible `AssemblyLoadContext` so it can resolve widget dependencies and unload an edited widget. This is not a security sandbox: C# and DLL widgets run in process with the current user's Windows permissions. Review code before loading it.

## Widget contract

Provide one public, concrete class with a public parameterless constructor. The required members are `Id`, `Name` and `ReadAsync`. Keep `Id` and `Name` within 80 characters. IDs accept ASCII letters, digits, dots, hyphens and underscores. Changing an ID breaks the association with saved settings.

| Member | What DeskBars does |
| --- | --- |
| `Id`, `Name`, `Category`, `Description`, `Tooltip` | Uses this metadata for saved assignments, the widget library, and the default tooltip. |
| `ReadAsync(context, cancellationToken)` | Schedules one background read at a time per widget instance while it is used by a visible bar. `Refresh` defines the default interval and the bounds or choices available to the user. |
| `IsConfigurable`, `Settings` | Builds and validates a form from the declared fields. Returns typed values through `context.Parameter("key", fallback)`. |
| `MigrateSettings(settings)` | Calls this optional method before applying saved settings. Use it to migrate older keys or values. |
| [`ClickAction`](../WidgetSdk/WidgetAction.cs) | Runs on click in place of scheduled reads. Use `RunWithContextAsync` for access to settings, the progress callback for live status, and `WidgetActionResult` for the final result. |
| `IDisposable.Dispose()` | Releases widget-owned resources when the widget unloads. Implement it when needed. |

A [`WidgetReading`](../WidgetSdk/WidgetReading.cs) supplies the displayed value and can include a tooltip, a meter, trend data, or a link. The host renders that data. Pass the cancellation token to file and network calls so DeskBars can stop pending work when it unloads a widget.

### Choose a pattern from the built-in widgets

| Goal | Source to read | Contract to use |
| --- | --- | --- |
| Draw a percentage | [Memory](../Widgets/Memory.cs) | Set `ShowMeter` and return `Percent` from 0 to 100. |
| Plot two series | [Network traffic](../Widgets/NetworkTraffic.cs) | Set `ShowTrend` and return `Trends` in chronological order. Use `double.NaN` for gaps. |
| Flag new content | [RSS](../Widgets/Rss.cs) | Set `ShowActivityIndicator` and return `Activity` with a stable scope and item ID. |
| Configure multiple routes | [TransMilenio](../Widgets/TransMilenio.cs) | Use `SettingsPerBar` and mark each route-specific field `PerInstance`. |
| Run only on demand | [Speed test](../Widgets/SpeedTest.cs) | Declare `ClickAction` and report progress. The interface still requires `ReadAsync`. |

### Handle delays and failures

The [scheduler](../WidgetRuntime/WidgetPlugin.cs) measures the interval from the start of a read. It waits for that read to finish before starting another on the same instance. Reuse an HTTP client, set a finite timeout and pass the cancellation token through each asynchronous operation. Unloading waits for a pending read to finish before disposal.

Return a short unavailable value with a useful `Detail` when a request fails. Set `RetryAfter` to the earliest permitted retry time if the provider asks you to back off. Unhandled read exceptions produce a generic error. Keep credentials and response bodies out of tooltips.

### Links and icons

Enable `ShowLinkButton` to open a reading’s HTTPS link from a dedicated external-link button.

For a changing icon, declare the PNG filenames in `IDeskBarsWidget.IconFiles`, keep those files beside the widget, and return one filename in `WidgetReading.IconFile`. The host preloads up to 16 alternatives and falls back to the widget's default `IconFile` when a reading has no matching icon.

## Configuration fields and validation

Set `IsConfigurable` to true. Give each field a unique key of up to 60 characters. Keys beginning with `$` are reserved. For automatic widgets, DeskBars adds **Refresh every** from `WidgetRefresh`. Keep the default within the bounds, from 1 to 86,400 seconds. Per-bar configuration is available for configurable automatic widgets without a `Clock` or `ClickAction`.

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

A dropdown can also provide a `WidgetSettingLookup` for choices loaded on demand. Set `DependsOn` to another field's key for a dependent list. DeskBars clears the dependent selection when the parent changes and passes that parent's current value to the lookup when the list opens.

Read a number with `context.Parameter("limit", 10m)`. An integer fallback like `10` requests an integer and silently misses a validated decimal. For exact parsing rules, see [WidgetConfiguration](../Configuration/WidgetConfiguration.cs).

## Troubleshooting

| Symptom | Check |
| --- | --- |
| Widget missing | Open the running app's folder from the library. Check the extension, unique ID, library switch and any compilation error. |
| Old value after editing | Check for a failed compilation, then check the refresh interval and provider backoff. |
| Dash instead of data | Hover for details. Check required settings, the data source and any credentials available to the running process. |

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
