using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DesktopBars;

/// <summary>Hosts the bundled dashboard and exchanges JSON messages with its local page.</summary>
internal sealed class EditorBridge(WebView2 view, Action<JsonElement> onCommand, Action<string> onLoadError) : IDisposable
{
    // WebView2 maps this reserved hostname to Ui. The editor has no remote server.
    private const string VirtualHost = "desk-bars.invalid";
    private const string Page = "https://" + VirtualHost + "/index.html";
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
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profileDirectory);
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
                if (!args.IsSuccess && !disposed) onLoadError("The local editor could not be opened.");
            };
            web.Navigate(Page);
        }
        catch (Exception error) when (error is WebView2RuntimeNotFoundException or InvalidOperationException or
                                     UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            if (disposed) return;
            onLoadError(error is WebView2RuntimeNotFoundException
                ? "DeskBars needs the Microsoft Edge WebView2 Runtime to open its editor."
                : "The DeskBars editor could not start.");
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
        if (json.Length > 4096) return;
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
