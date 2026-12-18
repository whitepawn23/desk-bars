# DeskBars

DeskBars adds customizable bars to your Windows desktop. Use a bar to see when your bus arrives, follow commits in a GitHub repository, or check the time in another city. You can also write a widget in C# and load it while the app is running.

## Install

1. Open the [latest release](https://github.com/whitepawn23/desk-bars/releases/latest) and download `DeskBars-<version>-win-x64.zip` under **Assets**.
2. Extract the entire ZIP to a writable folder, such as `%LOCALAPPDATA%\Programs\DeskBars`.
3. Run `DesktopBars.exe` from that folder. The ZIP includes the .NET runtime. If DeskBars reports that WebView2 is missing, install the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download-section).

## Set up your first bar

1. Click **+** beside **Your Bars**. In **Widgets**, search for a widget and turn it on. Use **Reorder on bar** to move it.
2. Open **Widget library** to enable a missing widget or change library settings with its gear. Some widgets, such as TransMilenio, keep their route or instance settings in the bar.
3. For a commute bar, open **Widgets → Mobility → TransMilenio → Add route**. Choose a route, then a stop it serves. Hover over the result to check whether it uses live data or the published schedule.
4. In **Layout**, float the bar or dock it to the left or right of a monitor. To use an empty stretch of the taskbar, choose **Floating** and enable **Allow over taskbar**.

**Updating?** Choose **Exit** first. Back up custom files in `Widgets` before replacing the app. Your layout and settings live in `%LOCALAPPDATA%\DeskBars\bars.json`.

Closing the dashboard leaves your bars running. Reopen the dashboard from the DeskBars icon in the Windows notification area, or choose **Exit** to stop the app.

To launch DeskBars when you sign in, open the settings gear next to the DeskBars logo and turn on **Start with Windows**. This is off by default. At sign-in, DeskBars restores your bars and keeps the dashboard in the notification area.

![DeskBars settings showing the app version and the Start with Windows switch](docs/images/settings.jpg)

## Why I built it

I missed being able to make my own Windows toolbars. I had room to spare on the left of my taskbar and plenty of ideas for what to put there. My daughter takes TransMilenio to work in Bogotá, so one question stuck with me. How long until the next bus reaches her stop? Today, that's something a DeskBars widget can show.

## Build your own widget

Implement `IDeskBarsWidget` in a C# file and save it in the `Widgets` folder. Your class reads the data and describes what to display. DeskBars handles refresh, settings and rendering on the bar.

The developer guide starts with a working UTC clock you can copy. It explains each required member and shows where to find examples of settings, charts, indicators and tooltips. [Write a C# widget](docs/development.md)

## Contributions

Fork the repository and open a pull request. The project owner reviews contributions and merges them into `main`.

## License

DeskBars is licensed under the [Apache License 2.0](LICENSE).
