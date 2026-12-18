# Write a C# widget for DeskBars

## Run your first widget

1. Find the folder containing the `DesktopBars.exe` you run.
2. Save the code below as `Widgets/UtcClock.cs` in that folder.
3. Open **Widget library** and find **UTC clock**. Enable it if needed. Select a bar, open **Widgets**, and turn it on. You should see the current UTC time.
4. Change `"HH:mm:ss"` to `"HH:mm"` and save. DeskBars reloads the file while it runs.

```csharp
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Displays the current time in UTC.</summary>
public sealed class UtcClockWidget : IDeskBarsWidget
{
    /// <inheritdoc/>
    public string Id => "example.utc-clock";

    /// <inheritdoc/>
    public string Name => "UTC clock";

    /// <inheritdoc/>
    public string Description => "Shows the current time in UTC.";

    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(
        new WidgetStandardPresentation(
            DetailBodyWidth: 100,
            CompactHeaderWidth: 68,
            CompactBodyWidth: 76));

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(
        WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var utc = context.LocalTime.ToUniversalTime();
        var time = utc.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        return ValueTask.FromResult(new WidgetReading(time)
        {
            Tooltip = utc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)
        });
    }
}
```

If **UTC clock** is missing, check that the file ends in `.cs` and is in the `Widgets` folder next to the running executable. If the dashboard reports a compile error, use the filename and line number to find it. When an edit fails to compile, DeskBars keeps the previous working version. Removing the source unloads the widget.

## Implement the interface

Export one public, concrete `IDeskBarsWidget` class per source file. Give it a public parameterless constructor. Only four members are required.

| Member | What to supply |
| --- | --- |
| `Id` | A unique, permanent key, such as `yourname.build-status`. DeskBars uses it for bar assignments and settings. Keep it when the file or display name changes. |
| `Name` | The library name and the default heading. |
| `Presentation` | The Detailed and Compact layouts. Use `WidgetPresentation.Standard(...)` for an ordinary heading and value. |
| `ReadAsync(context, cancellationToken)` | Obtain one reading from your source and return a `WidgetReading`. |

`Description` tells people what the widget shows. `Category` groups related widgets. `Tooltip` supplies default hover text and a reading can override it. Use `<inheritdoc/>` for the interface contract and document your own methods where inputs, units or fallback behavior need explanation.

### Read data in `ReadAsync`

`WidgetContext` gives you the time at which the host scheduled the read and validated settings for that instance. Fetch and parse API, file or Windows data in this method. The host schedules reads through `Refresh` and runs one automatic read at a time per instance, off the UI thread.

Pass the cancellation token to asynchronous work, set a finite network timeout, and reuse the HTTP client. Return a short value and useful tooltip when the provider is unavailable or has no data. Use `WidgetReading.RetryAfter` when the provider specifies when you can retry. Implement `IDisposable` if your widget owns resources that need cleanup.

See the XML reference for [IDeskBarsWidget and WidgetContext](../WidgetSdk/IDeskBarsWidget.cs) and [WidgetReading](../WidgetSdk/WidgetReading.cs).

## Lay out the reading

| View | Regions |
| --- | --- |
| Detailed | Header above Body, with an optional Footer below. Without a Footer, the Body can use the available height. |
| Compact | Header and Body on one line. |
| Tooltip | Body and an optional Footer, for example for the source or a short action hint. |

To use a custom layout, give each region a width in WPF device-independent pixels, a `WidgetAnchor`, and a factory that creates a WPF element. The factory runs on the UI thread. Use `IWidgetRenderContext` to bind the element to the reading.

| | Left | Center | Right |
| --- | --- | --- | --- |
| Top | `TopLeft` | `TopCenter` | `TopRight` |
| Middle | `MiddleLeft` | `Center` | `MiddleRight` |
| Bottom | `BottomLeft` | `BottomCenter` | `BottomRight` |

The bar editor's **Width** slider adjusts the Body. A detailed Header or Footer can opt to follow it. For Compact, size the regions for the longest value you expect, including units.

Reuse the components in the [presentation SDK](../WidgetSdk/WidgetPresentation.cs).

- `WidgetVisuals.Readout` renders a value or meter. `Trend` plots `WidgetReading.Trends`. See [CPU](../Widgets/Cpu.cs) for a meter and a detailed footer.
- `WidgetVisuals.MarqueeText` scrolls a headline that exceeds the available width and pauses on hover and between passes. See [RSS](../Widgets/Rss.cs).
- `WidgetIndicatorPlacement` puts a shared dot in Header or Body. Use `Activity` with a stable item ID for unread updates, or `Status` for live and fallback data. A hidden indicator releases its space.
- Use `TooltipLayout` with `TooltipBody` and `TooltipFooter` for a structured tooltip. Declare a status indicator in the tooltip layout to use the shared Live badge. See [Flights](../Widgets/FlightsNearby.cs).
- DeskBars shows a loader in the Body while it waits for the first useful reading.

## Add settings or a click action

Set `IsConfigurable` to `true` and declare your fields in `Settings`. DeskBars builds the form, validates the values and saves them. Read them with `context.Parameter<T>(key, fallback)`.

| Field kind | Value type | Common options |
| --- | --- | --- |
| `Text` | `string` | Required, length, pattern |
| `Number`, `Range` | `decimal` | Minimum, maximum, step |
| `Boolean` | `bool` | Default state |
| `DateTime` | `DateTime` | Local date and time |
| `Dropdown` | `string` | Fixed options or searchable lookup |
| `Url` | `Uri` | Absolute HTTP or HTTPS URL |

Use `SettingsPerBar` to support multiple configured instances and `PerInstance` for fields edited on an instance. See [TransMilenio](../Widgets/TransMilenio.cs) for a stop dropdown whose options depend on the selected route. Use `MigrateSettings` if a saved key changes. Make the migration safe to apply more than once.

For a task that starts on click, define `ClickAction`. Put the operation in `RunAsync`, or use `RunWithContextAsync` if it needs settings. Report progress through `WidgetActionProgress` and return a `WidgetActionResult`. Action widgets still implement the required `ReadAsync` member. The automatic scheduler skips them. See the [action contract](../WidgetSdk/WidgetAction.cs) and [Speed Test](../Widgets/SpeedTest.cs).

## Files and dependencies

DeskBars uses .NET 10, native WPF bars, and a WebView2 dashboard for settings. Roslyn compiles `.cs` files as C# 14 with the references shipped in `WidgetCompiler/`.

For a shared source file, put it in `Widgets/Shared/` and add `// deskbars:include Helper.cs` on the first line of your widget. The loader supports one include per file. For additional managed dependencies, build a `.widget.dll` and place those DLLs beside it. DeskBars also accepts `.widget.json` files for simple text, clock and local JSON displays.

Widgets run in the DeskBars process with your Windows permissions. Review source and dependencies before loading them, and keep credentials out of source, readings and tooltips.

### Widget images

For `Widgets/MyWidget.cs`, put its PNGs in `Widgets/assets/img/MyWidget/`. Keep `assets`, `img` and PNG filenames lowercase. Match the case of the widget filename when naming its folder. Drop the extension, or the full `.widget.dll` or `.widget.json` suffix.

Set `IconFile` to a filename such as `"mark.png"`. Declare alternative PNG filenames in `IconFiles` and select one with `WidgetReading.IconFile`. Existing widgets with PNGs next to their source can still load them.

If you use a coding agent, give it this guide, the SDK files linked above, a similar built-in widget and the real API documentation or a sanitized sample response. Ask for a single `.cs` file and check both views, invalid configuration, missing data and offline behavior.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) on Windows and run this from the repository root.

```powershell
dotnet publish .\DesktopBars.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o .\dist
```

Run `dist/DesktopBars.exe`. Keep the full folder together, including `Widgets/` and `WidgetCompiler/`.
