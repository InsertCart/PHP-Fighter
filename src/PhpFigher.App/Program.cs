using System.Diagnostics;
using PhpFigher.App;
using PhpFigher.Core.Services;

var paths = StackPaths.Discover();
var configStore = new StackConfigStore(paths);
var download = new DownloadService();
var catalog = new CatalogService(download);
var runtime = new RuntimeManager(paths, download, configStore);
var configGen = new ConfigGenerator(paths);
var services = new StackServiceManager(paths, configStore, runtime, configGen);

// If CLI subcommand provided (anything other than "ui"), run CLI and exit.
if (args.Length > 0 && !args[0].Equals("ui", StringComparison.OrdinalIgnoreCase))
{
    var cli = new CliRunner(paths, configStore, download, catalog, runtime, configGen, services);
    return await cli.RunAsync(args);
}

// Launch embedded cross-platform Web Control Panel
var cfg = configStore.LoadOrCreate();
paths.EnsureBaseDirectories(cfg.PublicRoot);

var uiPort = cfg.Ports.DashboardPort;
var noOpen = args.Contains("--no-open", StringComparer.OrdinalIgnoreCase);
for (var i = 0; i < args.Length - 1; i++)
{
    if (args[i].Equals("--port", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out var p))
    {
        uiPort = p;
    }
}

var panelUrl = $"http://127.0.0.1:{uiPort}/";

// If panel is already running on this port, just open the browser to it and exit cleanly.
if (!PortManager.IsPortAvailable(uiPort))
{
    if (!noOpen)
    {
        OpenBrowser(panelUrl);
    }
    Console.WriteLine($"phpfigher Control Panel is already running at {panelUrl}");
    return 0;
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls($"http://127.0.0.1:{uiPort}");

builder.Services.AddSingleton(paths);
builder.Services.AddSingleton(configStore);
builder.Services.AddSingleton(download);
builder.Services.AddSingleton(catalog);
builder.Services.AddSingleton(runtime);
builder.Services.AddSingleton(configGen);
builder.Services.AddSingleton(services);
builder.Services.AddSingleton<DownloadTaskTracker>();

var app = builder.Build();
app.MapGet("/api/health", () => Results.Ok(new { status = "ok", root = paths.RootDir }));
app.MapControlPanel();

app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine($"phpfigher Control Panel running at {panelUrl}");
    if (!noOpen)
    {
        OpenBrowser(panelUrl);
    }
});

await app.RunAsync();
return 0;

static void OpenBrowser(string url)
{
    try
    {
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        else if (OperatingSystem.IsMacOS())
        {
            Process.Start("open", url);
        }
        else
        {
            Process.Start("xdg-open", url);
        }
    }
    catch
    {
        // Ignore if running in headless environment
    }
}
