using PhpFigher.App;
using PhpFigher.Core.Services;
using PhpFigher.Web;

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

if (!PortManager.IsPortAvailable(uiPort))
{
    if (!noOpen)
    {
        ConfigFileHelper.OpenUrlInBrowser(panelUrl);
    }
    Console.WriteLine($"PHP-Fighter Control Panel is already running at {panelUrl}");
    return 0;
}

var app = ControlPanelHost.BuildWebApp(args, uiPort, paths, configStore, download, catalog, runtime, configGen, services);

app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine($"PHP-Fighter Control Panel running at {panelUrl}");
    if (!noOpen)
    {
        ConfigFileHelper.OpenUrlInBrowser(panelUrl);
    }
});

await app.RunAsync();
return 0;
