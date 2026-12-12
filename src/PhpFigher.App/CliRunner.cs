using PhpFigher.Core.Models;
using PhpFigher.Core.Services;

namespace PhpFigher.App;

public sealed class CliRunner
{
    private readonly StackPaths _paths;
    private readonly StackConfigStore _configStore;
    private readonly DownloadService _download;
    private readonly CatalogService _catalog;
    private readonly RuntimeManager _runtime;
    private readonly ConfigGenerator _configGen;
    private readonly StackServiceManager _services;

    public CliRunner(
        StackPaths paths,
        StackConfigStore configStore,
        DownloadService download,
        CatalogService catalog,
        RuntimeManager runtime,
        ConfigGenerator configGen,
        StackServiceManager services)
    {
        _paths = paths;
        _configStore = configStore;
        _download = download;
        _catalog = catalog;
        _runtime = runtime;
        _configGen = configGen;
        _services = services;
    }

    public async Task<int> RunAsync(string[] args, CancellationToken ct = default)
    {
        var cmd = args[0].ToLowerInvariant();
        try
        {
            switch (cmd)
            {
                case "help":
                case "-h":
                case "--help":
                    PrintHelp();
                    return 0;

                case "list-remote":
                    return await HandleListRemoteAsync(args.Skip(1).ToArray(), ct);

                case "install":
                    return await HandleInstallAsync(args.Skip(1).ToArray(), ct);

                case "list":
                    return HandleListInstalled();

                case "use":
                    return HandleUse(args.Skip(1).ToArray());

                case "port":
                    return HandlePort(args.Skip(1).ToArray());

                case "public":
                    return HandlePublic(args.Skip(1).ToArray());

                case "start":
                    if (args.Length > 1)
                        await _services.StartServiceAsync(args[1], Console.WriteLine, ct);
                    else
                        await _services.StartAllAsync(Console.WriteLine, ct);
                    PrintStatus();
                    return 0;

                case "stop":
                    if (args.Length > 1)
                        await _services.StopServiceAsync(args[1], Console.WriteLine, ct);
                    else
                        await _services.StopAllAsync(Console.WriteLine, ct);
                    return 0;

                case "restart":
                    if (args.Length > 1)
                    {
                        await _services.StopServiceAsync(args[1], Console.WriteLine, ct);
                        await _services.StartServiceAsync(args[1], Console.WriteLine, ct);
                    }
                    else
                    {
                        await _services.StopAllAsync(Console.WriteLine, ct);
                        await _services.StartAllAsync(Console.WriteLine, ct);
                    }
                    PrintStatus();
                    return 0;

                case "status":
                    PrintStatus();
                    return 0;

                case "db":
                    return await HandleDbAsync(args.Skip(1).ToArray(), ct);

                case "wordpress":
                    return await HandleWordPressAsync(args.Skip(1).ToArray(), ct);

                case "phpmyadmin":
                    return await HandlePhpMyAdminAsync(args.Skip(1).ToArray(), ct);

                default:
                    Console.Error.WriteLine($"Unknown command '{args[0]}'. Run 'help' for usage.");
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private async Task<int> HandleListRemoteAsync(string[] args, CancellationToken ct)
    {
        if (args.Length == 0 || !TryParseKind(args[0], out var kind))
        {
            Console.Error.WriteLine("Usage: list-remote <php|mysql|nginx|apache> [--archives]");
            return 1;
        }

        var archives = args.Contains("--archives", StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<PackageRelease> releases = kind switch
        {
            RuntimeKind.Php => await _catalog.GetPhpReleasesAsync(archives, ct),
            RuntimeKind.Mysql => await _catalog.GetMysqlReleasesAsync(ct),
            RuntimeKind.Nginx => await _catalog.GetNginxReleasesAsync(ct),
            RuntimeKind.Apache => await _catalog.GetApacheReleasesAsync(ct),
            _ => []
        };

        if (releases.Count == 0)
        {
            Console.WriteLine($"No remote binary releases listed for {kind} on {PlatformInfo.CurrentOs}.");
            return 0;
        }

        foreach (var r in releases.Take(40))
        {
            var lts = r.IsLts ? " [LTS]" : string.Empty;
            Console.WriteLine($"{r.Version,-12} {r.Variant,-12}{lts}  {r.FileName}");
        }
        return 0;
    }

    private async Task<int> HandleInstallAsync(string[] args, CancellationToken ct)
    {
        if (args.Length == 0 || !TryParseKind(args[0], out var kind))
        {
            Console.Error.WriteLine("Usage: install <php|mysql|nginx|apache> [version] [--variant ts|nts|fpm]");
            return 1;
        }

        string? version = null;
        string? variant = null;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i].Equals("--variant", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                variant = args[++i];
            }
            else if (!args[i].StartsWith('-'))
            {
                version = args[i];
            }
        }

        PackageRelease? release = null;
        switch (kind)
        {
            case RuntimeKind.Php:
                if (string.IsNullOrWhiteSpace(version))
                {
                    var all = await _catalog.GetPhpReleasesAsync(false, ct);
                    var defVariant = variant ?? (OperatingSystem.IsWindows() ? "nts" : "fpm");
                    release = all.FirstOrDefault(r => r.Variant.Equals(defVariant, StringComparison.OrdinalIgnoreCase))
                           ?? all.FirstOrDefault();
                }
                else
                {
                    release = await _catalog.ResolvePhpReleaseAsync(version, variant, ct);
                }
                break;

            case RuntimeKind.Mysql:
                if (string.IsNullOrWhiteSpace(version))
                {
                    var all = await _catalog.GetMysqlReleasesAsync(ct);
                    var preferred = all.FirstOrDefault(r => r.IsLts && r.Version.StartsWith("8.4.")) ?? all.FirstOrDefault();
                    if (preferred is not null)
                    {
                        release = await _catalog.ResolveMysqlReleaseAsync(preferred.Version, ct);
                    }
                }
                else
                {
                    release = await _catalog.ResolveMysqlReleaseAsync(version, ct);
                }
                break;

            case RuntimeKind.Nginx:
                var nginxList = await _catalog.GetNginxReleasesAsync(ct);
                release = string.IsNullOrWhiteSpace(version)
                    ? nginxList.FirstOrDefault()
                    : nginxList.FirstOrDefault(r => r.Version.Equals(version, StringComparison.OrdinalIgnoreCase) ||
                                                    r.Version.StartsWith(version + ".", StringComparison.OrdinalIgnoreCase));
                break;

            case RuntimeKind.Apache:
                var apacheList = await _catalog.GetApacheReleasesAsync(ct);
                release = string.IsNullOrWhiteSpace(version)
                    ? apacheList.FirstOrDefault()
                    : apacheList.FirstOrDefault(r => r.Version.Equals(version, StringComparison.OrdinalIgnoreCase) ||
                                                     r.Version.StartsWith(version + ".", StringComparison.OrdinalIgnoreCase));
                break;
        }

        if (release is null)
        {
            Console.Error.WriteLine($"Could not find matching {kind} release for '{version ?? "latest"}' on {PlatformInfo.CurrentOs}.");
            return 1;
        }

        Console.WriteLine($"Installing {release.Kind} {release.Version} ({release.Variant}) from {release.DownloadUrl} ...");
        long lastMb = -1;
        var progress = new Progress<DownloadProgress>(p =>
        {
            var mb = p.BytesReceived / (1024 * 1024);
            if (mb != lastMb)
            {
                lastMb = mb;
                var total = p.TotalBytes.HasValue ? $" / {p.TotalBytes.Value / (1024 * 1024)} MB" : string.Empty;
                Console.WriteLine($"  {mb} MB{total}");
            }
        });

        var installed = await _runtime.InstallAsync(release, setActive: true, progress, ct);
        Console.WriteLine($"Installed {installed.Kind} {installed.Version} ({installed.Variant}) at {installed.InstallPath}");
        return 0;
    }

    private int HandleListInstalled()
    {
        var config = _configStore.LoadOrCreate();
        Console.WriteLine($"Root:       {_paths.RootDir}");
        Console.WriteLine($"Public Dir: {_paths.ResolvePublicDir(config.PublicRoot)}");
        Console.WriteLine($"Web Server: {config.WebServer}");
        Console.WriteLine($"Ports:      HTTP={config.Ports.HttpPort}, MySQL={config.Ports.MysqlPort}, FastCGI={config.Ports.FastCgiPort}");
        Console.WriteLine();

        var installed = _runtime.ListInstalled();
        if (installed.Count == 0)
        {
            Console.WriteLine("No runtimes installed yet.");
            return 0;
        }

        foreach (var r in installed)
        {
            var key = RuntimeManager.FormatVersionKey(r.Version, r.Variant);
            var active = key.Equals(GetActiveKey(config, r.Kind), StringComparison.OrdinalIgnoreCase) ? " [ACTIVE]" : string.Empty;
            Console.WriteLine($"{r.Kind,-8} {key,-18}{active,-9} {r.InstallPath}");
        }
        return 0;
    }

    private int HandleUse(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Usage: use <apache|nginx> | use <php|mysql|apache|nginx> <version>");
            return 1;
        }

        var config = _configStore.LoadOrCreate();
        if (args.Length == 1 && Enum.TryParse<WebServerType>(args[0], true, out var server))
        {
            config.WebServer = server;
            _configStore.Save(config);
            _services.RegenerateServerConfigs();
            Console.WriteLine($"Active web server set to {config.WebServer}. Restart stack to apply.");
            return 0;
        }

        if (args.Length >= 2 && TryParseKind(args[0], out var kind))
        {
            var match = _runtime.ResolveActive(kind, args[1])
                ?? throw new InvalidOperationException($"{kind} version '{args[1]}' is not installed.");
            var key = RuntimeManager.FormatVersionKey(match.Version, match.Variant);

            switch (kind)
            {
                case RuntimeKind.Php: config.ActivePhpVersion = key; break;
                case RuntimeKind.Mysql: config.ActiveMysqlVersion = key; break;
                case RuntimeKind.Apache: config.ActiveApacheVersion = key; break;
                case RuntimeKind.Nginx: config.ActiveNginxVersion = key; break;
            }
            _configStore.Save(config);
            _services.RegenerateServerConfigs();
            Console.WriteLine($"Active {kind} set to {key}. Restart stack to apply.");
            return 0;
        }

        Console.Error.WriteLine("Invalid 'use' arguments.");
        return 1;
    }

    private int HandlePort(string[] args)
    {
        if (args.Length < 2 || !int.TryParse(args[1], out var port) || port is < 1 or > 65535)
        {
            Console.Error.WriteLine("Usage: port <http|https|mysql|fastcgi|dashboard> <1-65535>");
            return 1;
        }

        var config = _configStore.LoadOrCreate();
        switch (args[0].ToLowerInvariant())
        {
            case "http": config.Ports.HttpPort = port; break;
            case "https": config.Ports.HttpsPort = port; break;
            case "mysql": config.Ports.MysqlPort = port; break;
            case "fastcgi": config.Ports.FastCgiPort = port; break;
            case "dashboard": config.Ports.DashboardPort = port; break;
            default:
                Console.Error.WriteLine($"Unknown port target '{args[0]}'.");
                return 1;
        }

        _configStore.Save(config);
        _services.RegenerateServerConfigs();
        var available = PortManager.IsPortAvailable(port) ? "available" : "currently in use";
        Console.WriteLine($"Updated {args[0]} port to {port} ({available}).");
        return 0;
    }

    private int HandlePublic(string[] args)
    {
        if (args.Length == 0)
        {
            var cfg = _configStore.LoadOrCreate();
            Console.WriteLine($"Public root: {_paths.ResolvePublicDir(cfg.PublicRoot)}");
            return 0;
        }

        var config = _configStore.LoadOrCreate();
        config.PublicRoot = args[0];
        _configStore.Save(config);
        _services.RegenerateServerConfigs();
        Console.WriteLine($"Public root set to {_paths.ResolvePublicDir(config.PublicRoot)}");
        return 0;
    }

    private async Task<int> HandleDbAsync(string[] args, CancellationToken ct)
    {
        if (args.Length >= 1 && args[0].Equals("list", StringComparison.OrdinalIgnoreCase))
        {
            var dbs = await _services.ListDatabasesAsync(ct);
            foreach (var db in dbs)
            {
                Console.WriteLine(db);
            }
            return 0;
        }

        if (args.Length >= 2 && args[0].Equals("password", StringComparison.OrdinalIgnoreCase))
        {
            await _services.SetMysqlRootPasswordAsync(args[1], ct);
            Console.WriteLine("Updated MySQL root password.");
            return 0;
        }

        if (args.Length >= 2 && args[0].Equals("create", StringComparison.OrdinalIgnoreCase))
        {
            var dbName = args[1].Replace("`", string.Empty);
            await _services.ExecuteMysqlSqlAsync($"CREATE DATABASE IF NOT EXISTS `{dbName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;", ct);
            Console.WriteLine($"Database '{dbName}' is ready.");
            return 0;
        }

        if (args.Length >= 2 && args[0].Equals("sql", StringComparison.OrdinalIgnoreCase))
        {
            await _services.ExecuteMysqlSqlAsync(args[1], ct);
            Console.WriteLine("SQL executed successfully.");
            return 0;
        }

        Console.Error.WriteLine("Usage: db list | db create <name> | db password <newPass> | db sql \"<query>\"");
        return 1;
    }

    private async Task<int> HandlePhpMyAdminAsync(string[] args, CancellationToken ct)
    {
        var (ver, url, sha) = await _catalog.GetLatestPhpMyAdminAsync(ct);
        Console.WriteLine($"Downloading phpMyAdmin {ver} from {url}...");
        var dir = await _runtime.InstallPhpMyAdminAsync(url, sha, ct: ct);
        var cfg = _configStore.LoadOrCreate();
        _configGen.GeneratePhpMyAdminConfig(cfg);
        Console.WriteLine($"phpMyAdmin {ver} installed at {dir}");
        Console.WriteLine($"Restart Apache/Nginx and open: http://localhost:{cfg.Ports.HttpPort}/phpmyadmin/");
        return 0;
    }

    private async Task<int> HandleWordPressAsync(string[] args, CancellationToken ct)
    {
        var siteName = args.Length >= 2 && args[0].Equals("init", StringComparison.OrdinalIgnoreCase)
            ? args[1]
            : "wordpress";
        var dbName = siteName.Replace("-", "_").Replace(".", "_");

        var (wpVersion, wpUrl) = await _catalog.GetLatestWordPressAsync(ct);
        Console.WriteLine($"Downloading WordPress {wpVersion} from {wpUrl} into public/{siteName}...");
        var siteDir = await _runtime.InstallWordPressAsync(siteName, wpUrl, ct: ct);
        Console.WriteLine($"WordPress extracted to {siteDir}");

        var cfg = _configStore.LoadOrCreate();
        if (_runtime.ResolveActive(RuntimeKind.Mysql, cfg.ActiveMysqlVersion) is not null)
        {
            await _services.ExecuteMysqlSqlAsync($"CREATE DATABASE IF NOT EXISTS `{dbName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;", ct);
            Console.WriteLine($"Database '{dbName}' ready on 127.0.0.1:{cfg.Ports.MysqlPort}.");
        }

        var wpConfigSample = Path.Combine(siteDir, "wp-config-sample.php");
        var wpConfig = Path.Combine(siteDir, "wp-config.php");
        if (File.Exists(wpConfigSample) && !File.Exists(wpConfig))
        {
            var content = File.ReadAllText(wpConfigSample)
                .Replace("database_name_here", dbName)
                .Replace("username_here", "root")
                .Replace("password_here", cfg.MysqlRootPassword ?? string.Empty)
                .Replace("localhost", $"127.0.0.1:{cfg.Ports.MysqlPort}");
            File.WriteAllText(wpConfig, content);
            Console.WriteLine($"Generated {wpConfig} pointing to 127.0.0.1:{cfg.Ports.MysqlPort} (db: {dbName}).");
        }

        Console.WriteLine($"Open: {PlatformInfo.FormatLocalHttpUrl(cfg.Ports.HttpPort, $"{siteName}/")}");
        return 0;
    }

    private void PrintStatus()
    {
        var cfg = _configStore.LoadOrCreate();
        Console.WriteLine($"Stack URL: {PlatformInfo.FormatLocalHttpUrl(cfg.Ports.HttpPort)}  |  Public: {_paths.ResolvePublicDir(cfg.PublicRoot)}");
        foreach (var s in _services.GetStatus())
        {
            var state = s.IsRunning ? $"RUNNING (PID {s.ProcessId})" : "STOPPED";
            Console.WriteLine($"  {s.Name,-15} {state,-22} Port: {s.Port,-6} Version: {s.Version ?? "-"}");
        }
    }

    private static string? GetActiveKey(StackConfig cfg, RuntimeKind kind) => kind switch
    {
        RuntimeKind.Php => cfg.ActivePhpVersion,
        RuntimeKind.Mysql => cfg.ActiveMysqlVersion,
        RuntimeKind.Apache => cfg.ActiveApacheVersion,
        RuntimeKind.Nginx => cfg.ActiveNginxVersion,
        _ => null
    };

    private static bool TryParseKind(string value, out RuntimeKind kind) =>
        Enum.TryParse(value, true, out kind);

    private static void PrintHelp()
    {
        Console.WriteLine("""
            phpfigher - Portable Cross-Platform Local PHP & MySQL Stack

            Commands:
              (no args) / ui [--port 9876]               Start the Web Control Panel
              list-remote <php|mysql|nginx|apache> [--archives]
              install <php|mysql|nginx|apache> [version] [--variant ts|nts|fpm]
              list                                       Show installed runtimes & config
              use <apache|nginx>                         Switch active web server
              use <php|mysql|apache|nginx> <version>     Switch active runtime version
              port <http|mysql|fastcgi|dashboard> <port> Change port to avoid conflicts
              public [path]                              Get/set public website root folder
              start | stop | restart | status            Manage stack services
              db create <name> | db sql "<query>"        Run MySQL database actions
              wordpress init [folderName]                Download & configure WordPress in public/
            """);
    }
}
