using System.Diagnostics;
using System.Reflection;
using PhpFigher.Core.Models;
using PhpFigher.Core.Services;

namespace PhpFigher.App;

public static class WebUiEndpoints
{
    private const string FaviconSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">
          <rect width="64" height="64" rx="14" fill="#0284c7"/>
          <text x="50%" y="54%" dominant-baseline="middle" text-anchor="middle" fill="#ffffff" font-family="system-ui,sans-serif" font-weight="700" font-size="26">PF</text>
        </svg>
        """;

    public static void MapControlPanel(this WebApplication app)
    {
        app.MapGet("/favicon.ico", () => Results.Content(FaviconSvg, "image/svg+xml"));

        app.MapGet("/", () =>
        {
            var asm = Assembly.GetExecutingAssembly();
            var resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("index.html", StringComparison.OrdinalIgnoreCase));
            if (resName is null)
            {
                return Results.NotFound("Embedded UI resource missing.");
            }

            using var stream = asm.GetManifestResourceStream(resName)!;
            using var reader = new StreamReader(stream);
            return Results.Content(reader.ReadToEnd(), "text/html; charset=utf-8");
        });

        app.MapGet("/api/state", (
            StackPaths paths,
            StackConfigStore configStore,
            RuntimeManager runtime,
            StackServiceManager services) =>
        {
            var cfg = configStore.LoadOrCreate();
            var publicDir = paths.ResolvePublicDir(cfg.PublicRoot);
            var statuses = services.GetStatus();
            var installed = runtime.ListInstalled();

            var sites = Directory.Exists(publicDir)
                ? Directory.GetDirectories(publicDir)
                    .Select(Path.GetFileName)
                    .Where(n => !string.IsNullOrWhiteSpace(n) && !n.StartsWith('.'))
                    .OrderBy(n => n)
                    .ToArray()
                : [];

            return Results.Ok(new
            {
                rootDir = paths.RootDir,
                publicDir,
                os = PlatformInfo.CurrentOs.ToString(),
                arch = PlatformInfo.ArchString,
                vcRedistOk = PlatformInfo.HasWindowsVcRedist(),
                hasMysqlPassword = !string.IsNullOrEmpty(cfg.MysqlRootPassword),
                phpMyAdminInstalled = runtime.IsPhpMyAdminInstalled(),
                config = new
                {
                    cfg.PublicRoot,
                    cfg.WebServer,
                    cfg.ActivePhpVersion,
                    cfg.ActiveMysqlVersion,
                    cfg.ActiveApacheVersion,
                    cfg.ActiveNginxVersion,
                    cfg.Ports,
                    cfg.PhpExtensions
                },
                installed,
                services = statuses,
                sites,
                portStatus = new
                {
                    httpAvailable = PortManager.IsPortAvailable(cfg.Ports.HttpPort),
                    mysqlAvailable = PortManager.IsPortAvailable(cfg.Ports.MysqlPort),
                    fastCgiAvailable = PortManager.IsPortAvailable(cfg.Ports.FastCgiPort)
                }
            });
        });

        app.MapGet("/api/ports/suggest/{start:int}", (int start) =>
            Results.Ok(new { suggested = PortManager.FindNextAvailablePort(start) }));

        app.MapGet("/api/tasks/current", (DownloadTaskTracker tracker) =>
            Results.Ok(tracker.GetSnapshot()));

        app.MapGet("/api/wordpress/info", async (CatalogService catalog, CancellationToken ct) =>
        {
            var (version, url) = await catalog.GetLatestWordPressAsync(ct);
            return Results.Ok(new { version, downloadUrl = url });
        });

        app.MapGet("/api/catalog/{kind}", async (
            string kind,
            bool? archives,
            CatalogService catalog,
            CancellationToken ct) =>
        {
            if (!Enum.TryParse<RuntimeKind>(kind, true, out var parsed))
            {
                return Results.BadRequest(new { error = $"Unknown runtime kind '{kind}'." });
            }

            try
            {
                IReadOnlyList<PackageRelease> releases = parsed switch
                {
                    RuntimeKind.Php => await catalog.GetPhpReleasesAsync(archives ?? false, ct),
                    RuntimeKind.Mysql => await catalog.GetMysqlReleasesAsync(ct),
                    RuntimeKind.Nginx => await catalog.GetNginxReleasesAsync(ct),
                    RuntimeKind.Apache => await catalog.GetApacheReleasesAsync(ct),
                    _ => []
                };
                return Results.Ok(releases.Take(80));
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = $"Failed to fetch {kind} catalog: {ex.Message}" });
            }
        });

        app.MapPost("/api/install", async (
            InstallRequest req,
            CatalogService catalog,
            RuntimeManager runtime,
            DownloadTaskTracker tracker,
            CancellationToken ct) =>
        {
            if (!Enum.TryParse<RuntimeKind>(req.Kind, true, out var kind))
            {
                return Results.BadRequest(new { error = $"Invalid runtime kind '{req.Kind}'." });
            }

            try
            {
                PackageRelease? release = kind switch
                {
                    RuntimeKind.Php => await catalog.ResolvePhpReleaseAsync(req.Version, req.Variant, ct),
                    RuntimeKind.Mysql => await catalog.ResolveMysqlReleaseAsync(req.Version, ct),
                    RuntimeKind.Nginx => (await catalog.GetNginxReleasesAsync(ct))
                        .FirstOrDefault(r => r.Version.Equals(req.Version, StringComparison.OrdinalIgnoreCase)),
                    RuntimeKind.Apache => (await catalog.GetApacheReleasesAsync(ct))
                        .FirstOrDefault(r => r.Version.Equals(req.Version, StringComparison.OrdinalIgnoreCase)),
                    _ => null
                };

                if (release is null)
                {
                    return Results.NotFound(new { error = $"Could not find {kind} version '{req.Version}'." });
                }

                if (!tracker.TryStart($"Installing {release.Kind}", $"{release.Version} ({release.Variant})", release.DownloadUrl, out var jobId))
                {
                    return Results.Conflict(new { error = "Another download/installation is already in progress." });
                }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var progress = new Progress<DownloadProgress>(p => tracker.ReportProgress(p));
                        tracker.SetStage($"Downloading {release.FileName}...");
                        await runtime.InstallAsync(release, setActive: true, progress, CancellationToken.None);
                        tracker.Complete($"Installed {release.Kind} {release.Version} ({release.Variant})");
                    }
                    catch (Exception ex)
                    {
                        tracker.Fail(ex.Message);
                    }
                }, CancellationToken.None);

                return Results.Accepted($"/api/tasks/current", new
                {
                    jobId,
                    version = $"{release.Version} ({release.Variant})",
                    sourceUrl = release.DownloadUrl
                });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/config", (
            UpdateConfigRequest req,
            StackConfigStore configStore,
            StackServiceManager services) =>
        {
            try
            {
                var cfg = configStore.LoadOrCreate();

                if (!string.IsNullOrWhiteSpace(req.WebServer) &&
                    Enum.TryParse<WebServerType>(req.WebServer, true, out var ws))
                {
                    cfg.WebServer = ws;
                }
                if (!string.IsNullOrWhiteSpace(req.PublicRoot)) cfg.PublicRoot = req.PublicRoot.Trim();
                if (req.ActivePhpVersion is not null) cfg.ActivePhpVersion = req.ActivePhpVersion;
                if (req.ActiveMysqlVersion is not null) cfg.ActiveMysqlVersion = req.ActiveMysqlVersion;
                if (req.ActiveApacheVersion is not null) cfg.ActiveApacheVersion = req.ActiveApacheVersion;
                if (req.ActiveNginxVersion is not null) cfg.ActiveNginxVersion = req.ActiveNginxVersion;

                if (req.HttpPort is >= 1 and <= 65535) cfg.Ports.HttpPort = req.HttpPort.Value;
                if (req.MysqlPort is >= 1 and <= 65535) cfg.Ports.MysqlPort = req.MysqlPort.Value;
                if (req.FastCgiPort is >= 1 and <= 65535) cfg.Ports.FastCgiPort = req.FastCgiPort.Value;

                configStore.Save(cfg);
                services.RegenerateServerConfigs();
                return Results.Ok(cfg);
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/service/{name}/{action}", async (
            string name,
            string action,
            StackServiceManager services,
            CancellationToken ct) =>
        {
            var logs = new List<string>();
            try
            {
                switch (action.ToLowerInvariant())
                {
                    case "start":
                        await services.StartServiceAsync(name, logs.Add, ct);
                        break;
                    case "stop":
                        await services.StopServiceAsync(name, logs.Add, ct);
                        break;
                    case "restart":
                        await services.StopServiceAsync(name, logs.Add, ct);
                        await services.StartServiceAsync(name, logs.Add, ct);
                        break;
                    default:
                        return Results.BadRequest(new { error = $"Unknown service action '{action}'." });
                }

                return Results.Ok(new { logs, services = services.GetStatus() });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message, logs });
            }
        });

        app.MapPost("/api/stack/{action}", async (
            string action,
            StackServiceManager services,
            CancellationToken ct) =>
        {
            var logs = new List<string>();
            try
            {
                switch (action.ToLowerInvariant())
                {
                    case "start":
                        await services.StartAllAsync(logs.Add, ct);
                        break;
                    case "stop":
                        await services.StopAllAsync(logs.Add, ct);
                        break;
                    case "restart":
                        await services.StopAllAsync(logs.Add, ct);
                        await services.StartAllAsync(logs.Add, ct);
                        break;
                    default:
                        return Results.BadRequest(new { error = $"Unknown action '{action}'." });
                }

                return Results.Ok(new { logs, services = services.GetStatus() });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message, logs });
            }
        });

        app.MapGet("/api/db/list", async (StackServiceManager services, CancellationToken ct) =>
        {
            try
            {
                var dbs = await services.ListDatabasesAsync(ct);
                return Results.Ok(new { databases = dbs });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/db/drop", async (DbCreateRequest req, StackServiceManager services, CancellationToken ct) =>
        {
            try
            {
                await services.DropDatabaseAsync(req.Name, ct);
                return Results.Ok(new { dropped = req.Name });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/db/users", async (StackServiceManager services, CancellationToken ct) =>
        {
            try
            {
                var users = await services.ListMysqlUsersAsync(ct);
                return Results.Ok(new
                {
                    users = users.Select(u => new { user = u.User, host = u.Host })
                });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/db/password", async (DbPasswordRequest req, StackServiceManager services, CancellationToken ct) =>
        {
            try
            {
                await services.SetMysqlRootPasswordAsync(req.NewPassword ?? string.Empty, ct);
                return Results.Ok(new { updated = true, hasPassword = !string.IsNullOrEmpty(req.NewPassword) });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/db/user", async (DbUserRequest req, StackServiceManager services, CancellationToken ct) =>
        {
            try
            {
                await services.CreateMysqlUserAsync(
                    req.Username,
                    req.Host ?? "127.0.0.1",
                    req.Password ?? string.Empty,
                    req.Database,
                    ct);
                return Results.Ok(new { created = req.Username });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/phpmyadmin/info", async (
            CatalogService catalog,
            RuntimeManager runtime,
            StackConfigStore configStore,
            CancellationToken ct) =>
        {
            var cfg = configStore.LoadOrCreate();
            var (version, url, _) = await catalog.GetLatestPhpMyAdminAsync(ct);
            return Results.Ok(new
            {
                installed = runtime.IsPhpMyAdminInstalled(),
                version,
                downloadUrl = url,
                url = $"http://localhost:{cfg.Ports.HttpPort}/phpmyadmin/"
            });
        });

        app.MapPost("/api/phpmyadmin/install", async (
            CatalogService catalog,
            RuntimeManager runtime,
            ConfigGenerator configGen,
            StackConfigStore configStore,
            StackServiceManager services,
            DownloadTaskTracker tracker,
            CancellationToken ct) =>
        {
            var (version, url, sha) = await catalog.GetLatestPhpMyAdminAsync(ct);
            if (!tracker.TryStart("Installing phpMyAdmin", $"phpMyAdmin {version}", url, out var jobId))
            {
                return Results.Conflict(new { error = "Another download/installation is already in progress." });
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var progress = new Progress<DownloadProgress>(p => tracker.ReportProgress(p));
                    tracker.SetStage($"Downloading phpMyAdmin {version}...");
                    await runtime.InstallPhpMyAdminAsync(url, sha, progress, CancellationToken.None);

                    var cfg = configStore.LoadOrCreate();
                    configGen.GeneratePhpMyAdminConfig(cfg);

                    var webStatus = services.GetStatus()
                        .FirstOrDefault(s => s.Name.Equals(cfg.WebServer.ToString(), StringComparison.OrdinalIgnoreCase));
                    if (webStatus?.IsRunning == true)
                    {
                        tracker.SetStage($"Restarting {cfg.WebServer} to mount /phpmyadmin/...");
                        await services.StopServiceAsync(cfg.WebServer.ToString(), null, CancellationToken.None);
                        await services.StartServiceAsync(cfg.WebServer.ToString(), null, CancellationToken.None);
                    }

                    var pmaUrl = $"http://localhost:{cfg.Ports.HttpPort}/phpmyadmin/";
                    tracker.Complete($"phpMyAdmin {version} ready at {pmaUrl}", pmaUrl);
                }
                catch (Exception ex)
                {
                    tracker.Fail(ex.Message);
                }
            }, CancellationToken.None);

            return Results.Accepted("/api/tasks/current", new { jobId, version, sourceUrl = url });
        });

        app.MapPost("/api/db/create", async (
            DbCreateRequest req,
            StackServiceManager services,
            CancellationToken ct) =>
        {
            var cleanName = new string((req.Name ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
            if (string.IsNullOrWhiteSpace(cleanName))
            {
                return Results.BadRequest(new { error = "Please enter a valid database name (letters, digits, underscore)." });
            }

            try
            {
                await services.ExecuteMysqlSqlAsync(
                    $"CREATE DATABASE IF NOT EXISTS `{cleanName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;",
                    ct);
                return Results.Ok(new { database = cleanName });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/wordpress/init", async (
            WpInitRequest req,
            CatalogService catalog,
            RuntimeManager runtime,
            StackServiceManager services,
            StackConfigStore configStore,
            DownloadTaskTracker tracker,
            CancellationToken ct) =>
        {
            var rawSite = string.IsNullOrWhiteSpace(req.SiteName) ? "wordpress" : req.SiteName.Trim();
            var siteName = new string(rawSite.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
            if (string.IsNullOrWhiteSpace(siteName))
            {
                return Results.BadRequest(new { error = "Invalid folder name for WordPress." });
            }

            var dbName = new string(siteName.Replace('-', '_').Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
            var (wpVersion, wpUrl) = await catalog.GetLatestWordPressAsync(ct);

            if (!tracker.TryStart($"Installing WordPress into public/{siteName}", $"WordPress {wpVersion}", wpUrl, out var jobId))
            {
                return Results.Conflict(new { error = "Another download/installation is already in progress." });
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var progress = new Progress<DownloadProgress>(p => tracker.ReportProgress(p));
                    tracker.SetStage($"Downloading WordPress {wpVersion} from {wpUrl}...");
                    var siteDir = await runtime.InstallWordPressAsync(siteName, wpUrl, progress, CancellationToken.None);

                    var cfg = configStore.LoadOrCreate();
                    if (runtime.ResolveActive(RuntimeKind.Mysql, cfg.ActiveMysqlVersion) is not null)
                    {
                        tracker.SetStage($"Ensuring MySQL is running & creating database '{dbName}'...");
                        await services.ExecuteMysqlSqlAsync(
                            $"CREATE DATABASE IF NOT EXISTS `{dbName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;",
                            CancellationToken.None);
                    }

                    tracker.SetStage("Configuring wp-config.php...");
                    var sample = Path.Combine(siteDir, "wp-config-sample.php");
                    var target = Path.Combine(siteDir, "wp-config.php");
                    if (File.Exists(sample) && !File.Exists(target))
                    {
                        var content = File.ReadAllText(sample)
                            .Replace("database_name_here", dbName)
                            .Replace("username_here", "root")
                            .Replace("password_here", cfg.MysqlRootPassword ?? string.Empty)
                            .Replace("localhost", $"127.0.0.1:{cfg.Ports.MysqlPort}");
                        File.WriteAllText(target, content);
                    }

                    var siteUrl = $"http://localhost:{cfg.Ports.HttpPort}/{siteName}/";
                    tracker.Complete($"WordPress {wpVersion} ready at {siteUrl}", siteUrl);
                }
                catch (Exception ex)
                {
                    tracker.Fail(ex.Message);
                }
            }, CancellationToken.None);

            return Results.Accepted("/api/tasks/current", new
            {
                jobId,
                version = wpVersion,
                sourceUrl = wpUrl,
                database = dbName
            });
        });

        app.MapGet("/api/logs/{name}", (string name, StackPaths paths) =>
        {
            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "php-error.log", "mysql-error.log", "nginx-error.log", "nginx-access.log", "apache-error.log"
            };
            if (!allowed.Contains(name))
            {
                return Results.BadRequest(new { error = "Unsupported log file." });
            }

            var path = Path.Combine(paths.LogsDir, name);
            if (!File.Exists(path))
            {
                return Results.Ok(new { name, lines = Array.Empty<string>() });
            }

            var lines = File.ReadLines(path).TakeLast(120).ToArray();
            return Results.Ok(new { name, lines });
        });

        app.MapGet("/api/configs", (
            StackPaths paths,
            StackConfigStore configStore,
            RuntimeManager runtime,
            ConfigGenerator configGen,
            StackServiceManager services) =>
        {
            services.RegenerateServerConfigs();
            var files = BuildConfigFileList(paths, configStore, runtime, configGen, services);
            var cfg = configStore.LoadOrCreate();
            return Results.Ok(new
            {
                configDir = paths.ConfigDir,
                publicDir = paths.ResolvePublicDir(cfg.PublicRoot),
                files = files.Select(f => new { f.Id, f.Label, f.Path, exists = File.Exists(f.Path) })
            });
        });

        app.MapGet("/api/configs/{id}", (
            string id,
            StackPaths paths,
            StackConfigStore configStore,
            RuntimeManager runtime,
            ConfigGenerator configGen,
            StackServiceManager services) =>
        {
            var entry = BuildConfigFileList(paths, configStore, runtime, configGen, services)
                .FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                return Results.NotFound(new { error = $"Unknown config '{id}'." });
            }

            if (!File.Exists(entry.Path))
            {
                services.RegenerateServerConfigs();
            }

            var content = File.Exists(entry.Path) ? File.ReadAllText(entry.Path) : string.Empty;
            return Results.Ok(new { entry.Id, entry.Label, entry.Path, content });
        });

        app.MapPost("/api/configs/{id}", (
            string id,
            ConfigContentRequest req,
            StackPaths paths,
            StackConfigStore configStore,
            RuntimeManager runtime,
            ConfigGenerator configGen,
            StackServiceManager services) =>
        {
            var entry = BuildConfigFileList(paths, configStore, runtime, configGen, services)
                .FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                return Results.NotFound(new { error = $"Unknown config '{id}'." });
            }

            Directory.CreateDirectory(Path.GetDirectoryName(entry.Path)!);
            File.WriteAllText(entry.Path, req.Content ?? string.Empty);
            return Results.Ok(new { entry.Id, entry.Path, saved = true });
        });

        app.MapPost("/api/configs/{id}/reset", (
            string id,
            StackPaths paths,
            StackConfigStore configStore,
            RuntimeManager runtime,
            ConfigGenerator configGen,
            StackServiceManager services) =>
        {
            var cfg = configStore.LoadOrCreate();
            var php = services.ResolvePhpForWebServer(cfg);
            switch (id.ToLowerInvariant())
            {
                case "php-ini":
                    if (php is null) return Results.BadRequest(new { error = "No active PHP installed." });
                    configGen.EnsurePhpIni(cfg, php, overwrite: true);
                    break;
                case "httpd-vhosts":
                    if (File.Exists(configGen.HttpdVhostsPath)) File.Delete(configGen.HttpdVhostsPath);
                    configGen.EnsureVhostsFiles();
                    break;
                case "nginx-vhosts":
                    if (File.Exists(configGen.NginxVhostsPath)) File.Delete(configGen.NginxVhostsPath);
                    configGen.EnsureVhostsFiles();
                    break;
                default:
                    services.RegenerateServerConfigs();
                    break;
            }

            var entry = BuildConfigFileList(paths, configStore, runtime, configGen, services)
                .First(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            var content = File.Exists(entry.Path) ? File.ReadAllText(entry.Path) : string.Empty;
            return Results.Ok(new { entry.Id, entry.Label, entry.Path, content });
        });

        app.MapPost("/api/vhosts/add", (
            AddVhostRequest req,
            StackPaths paths,
            StackConfigStore configStore,
            ConfigGenerator configGen,
            StackServiceManager services) =>
        {
            try
            {
                var domain = new string((req.Domain ?? string.Empty).Trim().ToLowerInvariant()
                    .Where(c => char.IsLetterOrDigit(c) || c is '.' or '-').ToArray());
                if (string.IsNullOrWhiteSpace(domain) || !domain.Contains('.'))
                {
                    return Results.BadRequest(new { error = "Enter a valid local domain (e.g. mysite.test or blog.local)." });
                }

                var cfg = configStore.LoadOrCreate();
                var rawFolder = string.IsNullOrWhiteSpace(req.Folder)
                    ? Path.Combine(cfg.PublicRoot, domain.Split('.')[0])
                    : req.Folder.Trim();

                var docRoot = Path.IsPathRooted(rawFolder)
                    ? Path.GetFullPath(rawFolder)
                    : Path.GetFullPath(Path.Combine(paths.RootDir, rawFolder));

                Directory.CreateDirectory(docRoot);
                var indexFile = Path.Combine(docRoot, "index.php");
                if (!File.Exists(indexFile) && !File.Exists(Path.Combine(docRoot, "index.html")))
                {
                    File.WriteAllText(indexFile, $"<?php\necho '<h1>{domain} is working!</h1><p>PHP ' . PHP_VERSION . '</p>';\n");
                }

                services.RegenerateServerConfigs();
                configGen.AddVirtualHost(cfg, domain, docRoot);

                return Results.Ok(new
                {
                    domain,
                    docRoot,
                    url = $"http://{domain}:{cfg.Ports.HttpPort}/",
                    hostsEntry = $"127.0.0.1 {domain}"
                });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/open-location", (
            OpenLocationRequest req,
            StackPaths paths,
            StackConfigStore configStore,
            RuntimeManager runtime,
            ConfigGenerator configGen,
            StackServiceManager services) =>
        {
            try
            {
                string? targetPath = null;
                if (!string.IsNullOrWhiteSpace(req.ConfigId))
                {
                    var entry = BuildConfigFileList(paths, configStore, runtime, configGen, services)
                        .FirstOrDefault(f => f.Id.Equals(req.ConfigId, StringComparison.OrdinalIgnoreCase));
                    if (entry is not null)
                    {
                        if (!File.Exists(entry.Path)) services.RegenerateServerConfigs();
                        targetPath = entry.Path;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(req.Path))
                {
                    var cfg = configStore.LoadOrCreate();
                    var publicDir = paths.ResolvePublicDir(cfg.PublicRoot);
                    var candidate = Path.GetFullPath(req.Path);
                    if (candidate.StartsWith(paths.RootDir, StringComparison.OrdinalIgnoreCase) ||
                        candidate.StartsWith(publicDir, StringComparison.OrdinalIgnoreCase))
                    {
                        targetPath = candidate;
                    }
                }

                if (string.IsNullOrWhiteSpace(targetPath))
                {
                    return Results.BadRequest(new { error = "Target path is invalid or outside PHP-Fighter workspace." });
                }

                OpenPathOnHost(targetPath, string.Equals(req.Mode, "edit", StringComparison.OrdinalIgnoreCase));
                return Results.Ok(new { opened = targetPath });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/app/shutdown", async (StackServiceManager services, IHostApplicationLifetime lifetime) =>
        {
            try { await services.StopAllAsync(); } catch { /* best effort */ }
            _ = Task.Run(async () =>
            {
                await Task.Delay(300);
                lifetime.StopApplication();
            });
            return Results.Ok(new { shuttingDown = true });
        });
    }

    public sealed record InstallRequest(string Kind, string Version, string? Variant);
    public sealed record UpdateConfigRequest(
        string? WebServer,
        string? PublicRoot,
        string? ActivePhpVersion,
        string? ActiveMysqlVersion,
        string? ActiveApacheVersion,
        string? ActiveNginxVersion,
        int? HttpPort,
        int? MysqlPort,
        int? FastCgiPort);
    public sealed record DbCreateRequest(string Name);
    public sealed record DbPasswordRequest(string? NewPassword);
    public sealed record DbUserRequest(string Username, string? Host, string? Password, string? Database);
    public sealed record WpInitRequest(string? SiteName);
    public sealed record ConfigContentRequest(string? Content);
    public sealed record AddVhostRequest(string Domain, string? Folder);
    public sealed record OpenLocationRequest(string? ConfigId, string? Path, string? Mode);

    private sealed record ConfigFileEntry(string Id, string Label, string Path);

    private static List<ConfigFileEntry> BuildConfigFileList(
        StackPaths paths,
        StackConfigStore configStore,
        RuntimeManager runtime,
        ConfigGenerator configGen,
        StackServiceManager services)
    {
        var cfg = configStore.LoadOrCreate();
        var php = services.ResolvePhpForWebServer(cfg);
        var phpLabel = php is not null
            ? $"PHP {php.Version} ({php.Variant}) — php.ini"
            : "PHP (php.ini)";
        var phpIniPath = php is not null
            ? configGen.GetPhpIniPath(php)
            : configGen.PhpIniPath;

        var list = new List<ConfigFileEntry>
        {
            new("php-ini", phpLabel, phpIniPath),
            new("httpd-conf", "Apache (httpd.conf)", configGen.HttpdConfPath),
            new("httpd-vhosts", "Apache VHosts (httpd-vhosts.conf)", configGen.HttpdVhostsPath),
            new("nginx-conf", "Nginx (nginx.conf)", configGen.NginxConfPath),
            new("nginx-vhosts", "Nginx VHosts (nginx-vhosts.conf)", configGen.NginxVhostsPath),
            new("my-ini", "MySQL (my.ini)", configGen.MyIniPath)
        };

        if (runtime.IsPhpMyAdminInstalled())
        {
            list.Add(new("phpmyadmin", "phpMyAdmin (config.inc.php)", Path.Combine(paths.PhpMyAdminDir, "config.inc.php")));
        }

        return list;
    }

    private static void OpenPathOnHost(string targetPath, bool openFileInEditor)
    {
        if (OperatingSystem.IsWindows())
        {
            if (openFileInEditor && File.Exists(targetPath))
            {
                Process.Start(new ProcessStartInfo(targetPath) { UseShellExecute = true });
                return;
            }

            if (File.Exists(targetPath))
            {
                Process.Start("explorer.exe", $"/select,\"{targetPath}\"");
                return;
            }

            Directory.CreateDirectory(targetPath);
            Process.Start("explorer.exe", $"\"{targetPath}\"");
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            if (openFileInEditor && File.Exists(targetPath))
            {
                Process.Start("open", $"\"{targetPath}\"");
            }
            else if (File.Exists(targetPath))
            {
                Process.Start("open", $"-R \"{targetPath}\"");
            }
            else
            {
                Directory.CreateDirectory(targetPath);
                Process.Start("open", $"\"{targetPath}\"");
            }
            return;
        }

        var dir = File.Exists(targetPath) ? Path.GetDirectoryName(targetPath)! : targetPath;
        Directory.CreateDirectory(dir);
        Process.Start("xdg-open", openFileInEditor && File.Exists(targetPath) ? targetPath : dir);
    }
}
