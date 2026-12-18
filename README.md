# DeskBars

DeskBars lets you build small, customizable bars for Windows. Choose the widgets, put each bar on the monitor where you need it, and switch between compact and detailed views.

![Two desktop bars showing system charts, Bogotá traffic, exchange rates and GitHub activity](docs/images/desktop-bars.png)

## What would you put on your desktop?

| If you want to… | Try this combination |
| --- | --- |
| Decide when to leave home in Bogotá | TransMilenio for your route and stop, traffic delays and weather |
| Follow a project across time zones | The latest GitHub commit, an RSS feed and clocks for your teammates’ cities |
| Follow the markets | An exchange rate, a stock quote and a cryptocurrency price |

## Install

1. Download the Windows x64 portable ZIP from [GitHub Releases](https://github.com/whitepawn23/desk-bars/releases). If no release is available yet, [build from source](docs/development.md#build-from-source).
2. Extract the complete ZIP to a writable folder. Keep `Ui`, `Widgets`, and `WidgetCompiler` beside `DesktopBars.exe`.
3. Run `DesktopBars.exe`. If DeskBars reports that WebView2 is missing, install the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download-section).

## Set up your first bar

1. Click **+** beside **Your Bars**. In **Widgets**, search for a widget and turn it on. Use **Reorder on bar** to move it.
2. Open **Widget library** to enable a missing widget or change its settings with the gear. For example, set your feed URL and title under **RSS**.
3. For a commute bar, open **Widgets → Mobility → TransMilenio → Add route**. Choose a route, then a stop it serves. Hover over the result to check whether it uses live data or the published schedule.
4. In **Layout**, float the bar or dock it to the left or right of a monitor. To use an empty stretch of the taskbar, choose **Floating** and enable **Allow over taskbar**.

**Updating?** Choose **Exit** first. Back up custom files in `Widgets` before replacing the app. Your layout and settings live in `%LOCALAPPDATA%\DeskBars\bars.json`.

Closing the dashboard leaves your bars running. Reopen the dashboard from the DeskBars icon in the Windows notification area, or choose **Exit** to stop the app.

![DeskBars dashboard showing widget assignments, per-widget scale and width, and content alignment](docs/images/dashboard.png)

## Why I built it

I missed being able to make my own Windows toolbars. I had room to spare on the left of my taskbar and plenty of ideas for what to put there. My daughter takes TransMilenio to work in Bogotá, so one question stuck with me. How long until the next bus reaches her stop? Today, that's something a DeskBars widget can show.

## Build your own widget

Have a report you check just for one number? [Display a local JSON file](docs/development.md#show-a-number-from-an-existing-report) or [write a C# widget](docs/development.md#create-a-widget) that queries your data source. DeskBars loads the file while running and handles settings, refreshes and display.

The [developer guide](docs/development.md) includes a [brief you can give a coding agent](docs/development.md#work-with-a-coding-agent). Review any code before loading it. Widgets run with your Windows permissions.

## Contributions

Fork the repository and open a pull request for changes. The project owner reviews and merges contributions; the `main` branch is maintainer-controlled.

## License

DeskBars is licensed under the [Apache License 2.0](LICENSE).
