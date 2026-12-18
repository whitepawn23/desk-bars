# DeskBars

DeskBars puts the information you check throughout the day in customizable bars on your Windows desktop. Place a bar along a screen edge, float it anywhere, or use a free spot on the taskbar. Each bar can show a compact glance or a more detailed view.

![Detailed and compact DeskBars bars on the Windows desktop](docs/images/desktop-bars.png)

## How it works

DeskBars uses WPF for native desktop bars and HTML, CSS, and JavaScript in WebView2 for its dashboard. Widgets implement the `IDeskBarsWidget` contract; the .NET host compiles C# widget files with Roslyn, schedules their reads, and renders the returned values. Widgets run with your Windows account permissions, so load only code you trust.

## Install

1. Download the Windows x64 portable ZIP from [GitHub Releases](https://github.com/whitepawn23/desk-bars/releases). If no release is available yet, [build from source](docs/development.md#build-from-source).
2. Extract the complete ZIP to a writable folder. Keep `Ui`, `Widgets`, and `WidgetCompiler` beside `DesktopBars.exe`.
3. Run `DesktopBars.exe`. If DeskBars reports that WebView2 is missing, install the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download-section).

## Set up your first bar

Click **+** beside **Your Bars** to create a bar with CPU and memory, then open **Widgets** to choose what it shows. **Layout** contains its position, monitor, height, compact or detailed presentation, separators, background, and border. A floating bar can be placed over unused taskbar space with **Allow over taskbar**.

Closing the dashboard leaves your bars running. Reopen the dashboard from the DeskBars icon in the Windows notification area, or choose **Exit** to stop the app.

![DeskBars dashboard showing widget assignments, per-widget scale and width, and content alignment](docs/images/dashboard.png)

## Why I built it

The small icons next to the Windows clock left little room for readable values and charts. I wanted that information in a bar I could place myself. My daughter's commute by TransMilenio gave me a reason to go further. A small bar that checks Bogotá traffic every five minutes could save her a trip to another page.

## Build your own widget

Save a C# file that implements `IDeskBarsWidget` in the `Widgets` folder and DeskBars loads it while running. Widgets run with your Windows account permissions, so only load code you trust. The [developer guide](docs/development.md) explains the contract, configuration, validation, and runtime.

## Contributions

Fork the repository and open a pull request for changes. The project owner reviews and merges contributions; the `main` branch is maintainer-controlled.

## License

DeskBars is licensed under the [Apache License 2.0](LICENSE), the same license as Plan Tracker.
