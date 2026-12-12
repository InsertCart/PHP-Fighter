using PhpFigher.Core.Services;
using PhpFigher.Web;

namespace PhpFigher.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        var paths = StackPaths.Discover();
        var configStore = new StackConfigStore(paths);
        var cfg = configStore.LoadOrCreate();
        paths.EnsureBaseDirectories(cfg.PublicRoot);

        using var mutex = new Mutex(true, "Local\\PhpFighterDesktop_SingleInstance", out var createdNew);
        if (!createdNew)
        {
            ConfigFileHelper.OpenUrlInBrowser($"http://127.0.0.1:{cfg.Ports.DashboardPort}/");
            return;
        }

        var download = new DownloadService();
        var catalog = new CatalogService(download);
        var runtime = new RuntimeManager(paths, download, configStore);
        var configGen = new ConfigGenerator(paths);
        var services = new StackServiceManager(paths, configStore, runtime, configGen);

        Microsoft.AspNetCore.Builder.WebApplication? webApp = null;
        if (PortManager.IsPortAvailable(cfg.Ports.DashboardPort))
        {
            webApp = ControlPanelHost.BuildWebApp(
                args,
                cfg.Ports.DashboardPort,
                paths,
                configStore,
                download,
                catalog,
                runtime,
                configGen,
                services);
            _ = Task.Run(() => webApp.RunAsync());
        }

        using var form = new MainForm(paths, configStore, runtime, configGen, services, webApp);
        if (webApp is not null)
        {
            webApp.Lifetime.ApplicationStopped.Register(() => form.ForceExitFromHost());
        }
        Application.Run(form);
    }
}
