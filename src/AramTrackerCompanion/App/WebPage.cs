using System.Runtime.InteropServices;
using System.Text.Json;
using AramTrackerCompanion.Ui;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AramTrackerCompanion.App;

internal sealed record AppCommand(string Name, JsonElement Args)
{
    public string? Text(string name) => J(name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public bool? Flag(string name) => J(name) is { ValueKind: JsonValueKind.True or JsonValueKind.False } value ? value.GetBoolean() : null;

    public int? Number(string name) => J(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number) ? (int)Math.Round(number) : null;

    public float Length(string name) => J(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetSingle(out var number) ? number : 0;

    private JsonElement? J(string name) => Args.ValueKind == JsonValueKind.Object && Args.TryGetProperty(name, out var value) ? value : null;
}

// One of the pages in Web/, in a window: served from inside the exe, without a way to the network except for art. What
// it shows comes from the app as JSON messages, and what's pressed comes back as commands.
internal sealed class WebPage
{
    public const string Origin = "https://app.companion.example";

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly string _file;
    private readonly string _website;
    private readonly bool _devTools = Environment.GetEnvironmentVariable("ARAMTRACKER_COMPANION_DEVTOOLS") == "1";
    private string? _pending;
    private bool _ready;

    public WebPage(string file, Uri website)
    {
        _file = file;
        _website = website.GetLeftPart(UriPartial.Authority);
        _web.DefaultBackgroundColor = Theme.Background;
    }

    public event Action<AppCommand>? CommandReceived;

    public Control View => _web;

    public CoreWebView2? Core => _web.CoreWebView2;

    // Held until the page says it's ready, then only the newest is sent.
    public void Post(string json)
    {
        if (!_ready || _web.CoreWebView2 is null)
        {
            _pending = json;
            return;
        }

        _web.CoreWebView2.PostWebMessageAsJson(json);
    }

    // False when the page couldn't start, which is logged.
    public async Task<bool> OpenAsync()
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppInfo.DataDirectory, "WebView2"));
            await _web.EnsureCoreWebView2Async(environment);
        }
        catch (Exception exception) when (exception is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            Log.Error("The window's page could not start", exception);
            return false;
        }

        var core = _web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = _devTools;
        core.Settings.AreDefaultContextMenusEnabled = _devTools;
        core.Settings.AreBrowserAcceleratorKeysEnabled = _devTools || WebAssets.DevelopmentFolder is not null;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = false;

        // Lets the page's own title bar drag the window, and double-click to maximise it.
        core.Settings.IsNonClientRegionSupportEnabled = true;

        core.AddWebResourceRequestedFilter(Origin + "/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += Serve;
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                OpenLink(e.Uri);
                return;
            }

            // A reload: the new page says when it's ready.
            _ready = false;
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            OpenLink(e.Uri);
        };
        core.WebMessageReceived += OnMessage;
        core.ProcessFailed += (_, e) =>
        {
            Log.Warn("The window's page stopped", ("kind", e.ProcessFailedKind));

            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            {
                _ready = false;
                core.Reload();
            }
        };

        core.Navigate($"{Origin}/{_file}");
        return true;
    }

    // Art comes from Riot's Data Dragon and CommunityDragon, and an achievement's own icon from the website. Nothing
    // else is loaded, and the page can't send anything anywhere.
    private string ContentSecurityPolicy() =>
        "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'; " +
        $"img-src 'self' data: https://ddragon.leagueoflegends.com https://raw.communitydragon.org {_website}; " +
        "connect-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    private void Serve(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var environment = _web.CoreWebView2.Environment;
        var path = new Uri(e.Request.Uri).AbsolutePath;
        var content = WebAssets.Read(path);

        if (content is null)
        {
            e.Response = environment.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain");
            return;
        }

        var headers = $"Content-Type: {WebAssets.ContentType(path)}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff";

        if (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            headers += $"\r\nContent-Security-Policy: {ContentSecurityPolicy()}";
        }

        e.Response = environment.CreateWebResourceResponse(new MemoryStream(content), 200, "OK", headers);
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AppCommand? command;

        try
        {
            using var document = JsonDocument.Parse(e.WebMessageAsJson);
            var root = document.RootElement;
            command = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                ? new AppCommand(name.GetString()!, root.TryGetProperty("args", out var args) ? args.Clone() : default)
                : null;
        }
        catch (JsonException)
        {
            return;
        }

        if (command is null)
        {
            return;
        }

        if (command.Name == "ready")
        {
            _ready = true;

            if (_pending is { } state)
            {
                _pending = null;
                _web.CoreWebView2.PostWebMessageAsJson(state);
            }
        }

        CommandReceived?.Invoke(command);
    }

    private void OpenLink(string url) =>
        CommandReceived?.Invoke(new AppCommand("openUrl", JsonSerializer.SerializeToElement(new { url })));
}
