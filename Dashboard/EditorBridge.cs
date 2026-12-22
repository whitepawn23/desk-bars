using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DesktopBars;

/// <summary>Hosts the bundled dashboard and exchanges JSON messages with its local page.</summary>
internal sealed class EditorBridge(IWebView2 view, Action<JsonElement> onCommand, Action<string> onLoadError, bool calendar = false, bool taxAdmin = false) : IDisposable
{
    // WebView2 maps this reserved hostname to Ui. The editor has no remote server.
    private const string VirtualHost = "desk-bars.invalid";
    private readonly string Page = "https://" + VirtualHost + (taxAdmin ? "/CalendarioTributario/index.html?admin" : calendar ? "/CalendarioTributario/index.html" : "/index.html");
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    private bool ready;
    private bool disposed;

    /// <summary>Reports whether the local dashboard has registered its message handler.</summary>
    internal bool CanPost => ready && !disposed && view.Source?.AbsoluteUri == Page;

    /// <summary>Loads the bundled editor into WebView2 using the supplied profile directory.</summary>
    internal async Task StartAsync(string profileDirectory)
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profileDirectory,
                options: new CoreWebView2EnvironmentOptions { Language = "es-CO" });
            if (disposed) return;
            await view.EnsureCoreWebView2Async(environment);
            if (disposed) return;

            var web = view.CoreWebView2;
            web.Settings.AreHostObjectsAllowed = false;
            web.Settings.AreDefaultScriptDialogsEnabled = false;
            web.Settings.AreDefaultContextMenusEnabled = false;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.IsStatusBarEnabled = false;
            web.Settings.IsZoomControlEnabled = false;
            web.SetVirtualHostNameToFolderMapping(VirtualHost, Path.Combine(AppContext.BaseDirectory, "Ui"),
                CoreWebView2HostResourceAccessKind.Deny);
            web.NavigationStarting += (_, args) => args.Cancel = args.Uri != Page;
            web.FrameNavigationStarting += (_, args) => args.Cancel = true;
            web.NewWindowRequested += (_, args) => args.Handled = true;
            web.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            web.WebMessageReceived += Receive;
            web.NavigationCompleted += (_, args) =>
            {
                if (!args.IsSuccess && !disposed) onLoadError("No se pudo abrir el editor local.");
            };
            web.Navigate(Page);
        }
        catch (Exception error) when (error is WebView2RuntimeNotFoundException or InvalidOperationException or
                                     UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            if (disposed) return;
            onLoadError(error is WebView2RuntimeNotFoundException
                ? "Desk Bars necesita Microsoft Edge WebView2 Runtime para abrir el editor."
                : "No se pudo iniciar el editor de Desk Bars.");
        }
    }

    /// <summary>Sends a dashboard state or command result using the editor's camel-case wire format.</summary>
    internal void Post<T>(T message)
    {
        if (CanPost) view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, Wire));
    }

    /// <summary>Validates the source and shape of an editor message before handling its command.</summary>
    private void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (disposed || args.Source != Page) return;
        var json = args.WebMessageAsJson;
        // The calendar moves CSV content and agenda chunks through the bridge. Dashboard commands remain small.
        if (json.Length > (calendar || taxAdmin ? 2_000_000 : 4096)) return;
        try
        {
            using var document = JsonDocument.Parse(json);
            var command = document.RootElement;
            if (command.ValueKind != JsonValueKind.Object) return;
            if (command.TryGetProperty("action", out var action) && action.ValueKind == JsonValueKind.String &&
                action.ValueEquals("ready"))
                ready = true;
            onCommand(command);
        }
        catch (JsonException) { }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        view.Dispose();
    }
}
