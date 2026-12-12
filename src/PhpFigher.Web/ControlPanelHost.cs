using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhpFigher.Core.Services;

namespace PhpFigher.Web;

public static class ControlPanelHost
{
    public static WebApplication BuildWebApp(
        string[] args,
        int uiPort,
        StackPaths paths,
        StackConfigStore configStore,
        DownloadService download,
        CatalogService catalog,
        RuntimeManager runtime,
        ConfigGenerator configGen,
        StackServiceManager services)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders();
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
        return app;
    }
}
