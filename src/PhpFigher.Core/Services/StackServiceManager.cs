using System.Diagnostics;
using System.Net.Sockets;
using PhpFigher.Core.Models;

namespace PhpFigher.Core.Services;

public sealed class StackServiceManager
{
    private readonly StackPaths _paths;
    private readonly StackConfigStore _configStore;
    private readonly RuntimeManager _runtimeManager;
    private readonly ConfigGenerator _configGen;

    public StackServiceManager(
        StackPaths paths,
        StackConfigStore configStore,
        RuntimeManager runtimeManager,
        ConfigGenerator configGen)
    {
        _paths = paths;
        _configStore = configStore;
        _runtimeManager = runtimeManager;
        _configGen = configGen;
    }

    public async Task StartAllAsync(Action<string>? log = null, CancellationToken ct = default)
    {
        var config = _configStore.LoadOrCreate();
        _paths.EnsureBaseDirectories(config.PublicRoot);

        var php = ResolvePhpForWebServer(config);
        var mysql = _runtimeManager.ResolveActive(RuntimeKind.Mysql, config.ActiveMysqlVersion);
        var web = ResolveActiveWebServer(config);

        if (php is null)
            throw new InvalidOperationException("No PHP version is installed. Install one first (e.g., 'install php 8.3').");
        if (mysql is null)
            throw new InvalidOperationException("No MySQL version is installed. Install one first (e.g., 'install mysql 8.4').");
        if (web is null)
            throw new InvalidOperationException($"No {config.WebServer} runtime is installed. Install it first.");

        if (OperatingSystem.IsWindows() && !PlatformInfo.HasWindowsVcRedist())
        {
            log?.Invoke("WARNING: Microsoft Visual C++ Redistributable (x64) was not detected. PHP/Apache/MySQL may fail to start.");
        }

        // Determine if FastCGI is needed (always for Nginx; or for Apache when mod_php isn't available)
        _configGen.EnsurePhpIni(config, php);
        if (!File.Exists(_configGen.MyIniPath))
        {
            _configGen.GenerateMyIni(config, mysql);
        }
        _configGen.GeneratePhpMyAdminConfig(config);

        var needsFastCgi = config.WebServer == WebServerType.Nginx;
        if (config.WebServer == WebServerType.Apache)
        {
            if (!File.Exists(_configGen.HttpdConfPath))
            {
                _configGen.GenerateHttpdConf(config, web, php, out var usesFastCgiProxy);
                needsFastCgi = usesFastCgiProxy;
            }
            else
            {
                var httpdContent = File.ReadAllText(_configGen.HttpdConfPath);
                needsFastCgi = httpdContent.Contains("proxy:fcgi://", StringComparison.OrdinalIgnoreCase);
            }
        }
        else if (!File.Exists(_configGen.NginxConfPath))
        {
            _configGen.GenerateNginxConf(config, web);
        }

        // Check port conflicts only for services not already running
        var currentStatus = GetStatus();
        if (!IsRunning(currentStatus, "MySQL") && !PortManager.IsPortAvailable(config.Ports.MysqlPort))
        {
            var next = PortManager.FindNextAvailablePort(config.Ports.MysqlPort + 1);
            throw new InvalidOperationException($"MySQL port {config.Ports.MysqlPort} is already in use. Switch port (suggested: {next}).");
        }
        if (!IsRunning(currentStatus, config.WebServer.ToString()) && !PortManager.IsPortAvailable(config.Ports.HttpPort))
        {
            var next = PortManager.FindNextAvailablePort(config.Ports.HttpPort + 1);
            throw new InvalidOperationException($"{config.WebServer} HTTP port {config.Ports.HttpPort} is already in use. Switch port (suggested: {next}).");
        }
        if (needsFastCgi && !IsRunning(currentStatus, "PHP FastCGI") && !PortManager.IsPortAvailable(config.Ports.FastCgiPort))
        {
            var next = PortManager.FindNextAvailablePort(config.Ports.FastCgiPort + 1);
            throw new InvalidOperationException($"PHP FastCGI port {config.Ports.FastCgiPort} is already in use. Switch port (suggested: {next}).");
        }

        await StartMysqlAsync(config, mysql, log, ct);

        if (needsFastCgi)
        {
            await StartFastCgiAsync(config, php, log, ct);
        }

        if (config.WebServer == WebServerType.Nginx)
        {
            await StartNginxAsync(config, web, log, ct);
        }
        else
        {
            await StartApacheAsync(config, web, php, log, ct);
        }
    }

    public async Task StartServiceAsync(string serviceName, Action<string>? log = null, CancellationToken ct = default)
    {
        var config = _configStore.LoadOrCreate();
        _paths.EnsureBaseDirectories(config.PublicRoot);

        switch (serviceName.Trim().ToLowerInvariant())
        {
            case "mysql":
                await EnsureMysqlRunningAsync(log, ct);
                break;

            case "nginx":
            case "apache":
            case "web":
                var targetWs = serviceName.Equals("nginx", StringComparison.OrdinalIgnoreCase)
                    ? WebServerType.Nginx
                    : serviceName.Equals("apache", StringComparison.OrdinalIgnoreCase)
                        ? WebServerType.Apache
                        : config.WebServer;

                if (config.WebServer != targetWs)
                {
                    await StopServiceAsync(config.WebServer.ToString(), log, ct);
                    config.WebServer = targetWs;
                    _configStore.Save(config);
                }

                var php = ResolvePhpForWebServer(config)
                    ?? throw new InvalidOperationException("No PHP version is installed.");
                var web = ResolveActiveWebServer(config)
                    ?? throw new InvalidOperationException($"No {config.WebServer} runtime is installed.");

                _configGen.EnsurePhpIni(config, php);
                _configGen.GeneratePhpMyAdminConfig(config);

                var needsFastCgi = config.WebServer == WebServerType.Nginx;
                if (config.WebServer == WebServerType.Apache)
                {
                    if (!File.Exists(_configGen.HttpdConfPath))
                    {
                        _configGen.GenerateHttpdConf(config, web, php, out var usesFastCgiProxy);
                        needsFastCgi = usesFastCgiProxy;
                    }
                    else
                    {
                        needsFastCgi = File.ReadAllText(_configGen.HttpdConfPath)
                            .Contains("proxy:fcgi://", StringComparison.OrdinalIgnoreCase);
                    }
                }
                else if (!File.Exists(_configGen.NginxConfPath))
                {
                    _configGen.GenerateNginxConf(config, web);
                }

                if (!ReadAlivePid(config.WebServer == WebServerType.Nginx ? "nginx.pid" : "httpd.pid",
                        config.WebServer == WebServerType.Nginx ? "nginx" : "httpd").HasValue &&
                    !PortManager.IsPortAvailable(config.Ports.HttpPort))
                {
                    var next = PortManager.FindNextAvailablePort(config.Ports.HttpPort + 1);
                    throw new InvalidOperationException($"{config.WebServer} HTTP port {config.Ports.HttpPort} is already in use (suggested: {next}).");
                }

                if (needsFastCgi)
                {
                    await StartFastCgiAsync(config, php, log, ct);
                }

                if (config.WebServer == WebServerType.Nginx)
                {
                    await StartNginxAsync(config, web, log, ct);
                }
                else
                {
                    await StartApacheAsync(config, web, php, log, ct);
                }
                break;

            case "php":
            case "php fastcgi":
            case "php-fastcgi":
            case "fastcgi":
                var activePhp = ResolvePhpForWebServer(config)
                    ?? throw new InvalidOperationException("No PHP version is installed.");
                _configGen.EnsurePhpIni(config, activePhp);
                if (!ReadAlivePid(OperatingSystem.IsWindows() ? "php-fcgi.pid" : "php-fpm.pid",
                        OperatingSystem.IsWindows() ? "php-cgi" : "php-fpm").HasValue &&
                    !PortManager.IsPortAvailable(config.Ports.FastCgiPort))
                {
                    var next = PortManager.FindNextAvailablePort(config.Ports.FastCgiPort + 1);
                    throw new InvalidOperationException($"FastCGI port {config.Ports.FastCgiPort} is already in use (suggested: {next}).");
                }
                await StartFastCgiAsync(config, activePhp, log, ct);
                break;

            default:
                throw new InvalidOperationException($"Unknown service '{serviceName}'.");
        }
    }

    public async Task StopServiceAsync(string serviceName, Action<string>? log = null, CancellationToken ct = default)
    {
        var config = _configStore.LoadOrCreate();
        switch (serviceName.Trim().ToLowerInvariant())
        {
            case "mysql":
                await StopByPidFileAsync("mysql.pid", "MySQL", log, () => ShutdownMysqlGracefully(config), ct);
                break;

            case "nginx":
                await StopByPidFileAsync("nginx.pid", "Nginx", log, () =>
                {
                    var nginx = _runtimeManager.ResolveActive(RuntimeKind.Nginx, config.ActiveNginxVersion);
                    if (nginx is not null)
                    {
                        TryRunShortCommand(nginx.ExecutablePath,
                            $"-s quit -c \"{_configGen.NginxConfPath}\" -p \"{nginx.InstallPath}\"");
                    }
                }, ct);
                break;

            case "apache":
            case "php (mod_php)":
                await StopByPidFileAsync("httpd.pid", "Apache", log, null, ct);
                break;

            case "php":
            case "php fastcgi":
            case "php-fastcgi":
            case "fastcgi":
                await StopByPidFileAsync("php-fcgi.pid", "PHP FastCGI", log, null, ct);
                await StopByPidFileAsync("php-fpm.pid", "PHP FastCGI", log, null, ct);
                break;

            default:
                throw new InvalidOperationException($"Unknown service '{serviceName}'.");
        }
    }

    public async Task StopAllAsync(Action<string>? log = null, CancellationToken ct = default)
    {
        var config = _configStore.LoadOrCreate();

        await StopByPidFileAsync("nginx.pid", "Nginx", log, () =>
        {
            var nginx = _runtimeManager.ResolveActive(RuntimeKind.Nginx, config.ActiveNginxVersion);
            if (nginx is not null)
            {
                TryRunShortCommand(nginx.ExecutablePath,
                    $"-s quit -c \"{_configGen.NginxConfPath}\" -p \"{nginx.InstallPath}\"");
            }
        }, ct);

        await StopByPidFileAsync("httpd.pid", "Apache", log, null, ct);
        await StopByPidFileAsync("php-fcgi.pid", "PHP FastCGI", log, null, ct);
        await StopByPidFileAsync("php-fpm.pid", "PHP FastCGI", log, null, ct);
        await StopByPidFileAsync("mysql.pid", "MySQL", log, () => ShutdownMysqlGracefully(config), ct);
    }

    private void ShutdownMysqlGracefully(StackConfig config)
    {
        var mysql = _runtimeManager.ResolveActive(RuntimeKind.Mysql, config.ActiveMysqlVersion);
        if (mysql is null) return;

        var admin = Path.Combine(mysql.InstallPath, "bin", "mysqladmin" + PlatformInfo.ExecutableExtension);
        if (!File.Exists(admin)) return;

        var env = string.IsNullOrEmpty(config.MysqlRootPassword)
            ? null
            : new Dictionary<string, string> { ["MYSQL_PWD"] = config.MysqlRootPassword };

        TryRunShortCommand(admin, $"--protocol=TCP -h 127.0.0.1 -P {config.Ports.MysqlPort} -u root shutdown", env);
    }

    public IReadOnlyList<ServiceStatus> GetStatus()
    {
        var config = _configStore.LoadOrCreate();
        var mysql = _runtimeManager.ResolveActive(RuntimeKind.Mysql, config.ActiveMysqlVersion);
        var php = ResolvePhpForWebServer(config);
        var web = ResolveActiveWebServer(config);

        var mysqlPid = ReadAlivePid("mysql.pid", "mysqld");
        var webPidFile = config.WebServer == WebServerType.Nginx ? "nginx.pid" : "httpd.pid";
        var webExeHint = config.WebServer == WebServerType.Nginx ? "nginx" : "httpd";
        var webPid = ReadAlivePid(webPidFile, webExeHint);
        var fcgiPid = OperatingSystem.IsWindows()
            ? ReadAlivePid("php-fcgi.pid", "php-cgi")
            : ReadAlivePid("php-fpm.pid", "php-fpm");

        var list = new List<ServiceStatus>
        {
            new(config.WebServer.ToString(), webPid.HasValue, webPid, config.Ports.HttpPort, web?.Version),
            new("MySQL", mysqlPid.HasValue, mysqlPid, config.Ports.MysqlPort, mysql?.Version)
        };

        if (config.WebServer == WebServerType.Nginx || fcgiPid.HasValue)
        {
            list.Add(new ServiceStatus("PHP FastCGI", fcgiPid.HasValue, fcgiPid, config.Ports.FastCgiPort, php?.Version));
        }
        else
        {
            list.Add(new ServiceStatus("PHP (mod_php)", webPid.HasValue, webPid, config.Ports.HttpPort, php?.Version));
        }

        return list;
    }

    public async Task EnsureMysqlRunningAsync(Action<string>? log = null, CancellationToken ct = default)
    {
        var config = _configStore.LoadOrCreate();
        var mysql = _runtimeManager.ResolveActive(RuntimeKind.Mysql, config.ActiveMysqlVersion)
            ?? throw new InvalidOperationException("No MySQL version is installed. Install MySQL first.");

        if (ReadAlivePid("mysql.pid", "mysqld").HasValue)
        {
            return;
        }

        if (!PortManager.IsPortAvailable(config.Ports.MysqlPort))
        {
            var next = PortManager.FindNextAvailablePort(config.Ports.MysqlPort + 1);
            throw new InvalidOperationException($"MySQL port {config.Ports.MysqlPort} is already in use. Change MySQL port (suggested: {next}).");
        }

        if (!File.Exists(_configGen.MyIniPath))
        {
            _configGen.GenerateMyIni(config, mysql);
        }
        await StartMysqlAsync(config, mysql, log, ct);
    }

    public void RegenerateServerConfigs()
    {
        var config = _configStore.LoadOrCreate();
        var php = ResolvePhpForWebServer(config);
        var mysql = _runtimeManager.ResolveActive(RuntimeKind.Mysql, config.ActiveMysqlVersion);
        var apache = _runtimeManager.ResolveActive(RuntimeKind.Apache, config.ActiveApacheVersion);
        var nginx = _runtimeManager.ResolveActive(RuntimeKind.Nginx, config.ActiveNginxVersion);

        if (php is not null) _configGen.EnsurePhpIni(config, php, overwrite: false);
        if (mysql is not null) _configGen.GenerateMyIni(config, mysql);
        if (apache is not null) _configGen.GenerateHttpdConf(config, apache, php, out _);
        if (nginx is not null) _configGen.GenerateNginxConf(config, nginx);
        _configGen.GeneratePhpMyAdminConfig(config);
    }

    public Task ExecuteMysqlSqlAsync(string sql, CancellationToken ct = default) =>
        ExecuteMysqlQueryLinesAsync(sql, ct);

    public async Task<IReadOnlyList<string>> ExecuteMysqlQueryLinesAsync(string sql, CancellationToken ct = default)
    {
        var config = _configStore.LoadOrCreate();
        var mysql = _runtimeManager.ResolveActive(RuntimeKind.Mysql, config.ActiveMysqlVersion)
            ?? throw new InvalidOperationException("No MySQL runtime installed.");

        await EnsureMysqlRunningAsync(ct: ct);

        var mysqlCli = Path.Combine(mysql.InstallPath, "bin", "mysql" + PlatformInfo.ExecutableExtension);
        if (!File.Exists(mysqlCli))
        {
            throw new FileNotFoundException($"MySQL client executable not found at {mysqlCli}");
        }

        var psi = new ProcessStartInfo(mysqlCli)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrEmpty(config.MysqlRootPassword))
        {
            psi.Environment["MYSQL_PWD"] = config.MysqlRootPassword;
        }
        psi.ArgumentList.Add("--protocol=TCP");
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-P");
        psi.ArgumentList.Add(config.Ports.MysqlPort.ToString());
        psi.ArgumentList.Add("-u");
        psi.ArgumentList.Add("root");
        psi.ArgumentList.Add("-N");
        psi.ArgumentList.Add("-B");
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(sql);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start mysql client.");
        var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);

        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"MySQL command failed ({proc.ExitCode}): {stderr} {stdout}".Trim());
        }

        return stdout
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToArray();
    }

    public async Task<IReadOnlyList<string>> ListDatabasesAsync(CancellationToken ct = default) =>
        await ExecuteMysqlQueryLinesAsync("SHOW DATABASES;", ct);

    public async Task DropDatabaseAsync(string dbName, CancellationToken ct = default)
    {
        var clean = SanitizeIdentifier(dbName);
        if (clean is "mysql" or "information_schema" or "performance_schema" or "sys")
        {
            throw new InvalidOperationException($"Cannot drop system database '{clean}'.");
        }

        await ExecuteMysqlSqlAsync($"DROP DATABASE IF EXISTS `{clean}`;", ct);
    }

    public async Task<IReadOnlyList<(string User, string Host)>> ListMysqlUsersAsync(CancellationToken ct = default)
    {
        var lines = await ExecuteMysqlQueryLinesAsync("SELECT User, Host FROM mysql.user ORDER BY User, Host;", ct);
        return lines
            .Select(l => l.Split('\t'))
            .Where(parts => parts.Length >= 2)
            .Select(parts => (parts[0], parts[1]))
            .ToArray();
    }

    public async Task SetMysqlRootPasswordAsync(string newPassword, CancellationToken ct = default)
    {
        var escaped = EscapeSqlLiteral(newPassword);
        var sql = $"""
            CREATE USER IF NOT EXISTS 'root'@'127.0.0.1' IDENTIFIED BY '{escaped}';
            GRANT ALL PRIVILEGES ON *.* TO 'root'@'127.0.0.1' WITH GRANT OPTION;
            ALTER USER 'root'@'127.0.0.1' IDENTIFIED BY '{escaped}';
            ALTER USER 'root'@'localhost' IDENTIFIED BY '{escaped}';
            FLUSH PRIVILEGES;
            """;

        await ExecuteMysqlSqlAsync(sql, ct);

        var config = _configStore.LoadOrCreate();
        config.MysqlRootPassword = string.IsNullOrEmpty(newPassword) ? null : newPassword;
        _configStore.Save(config);
    }

    public async Task CreateMysqlUserAsync(
        string username,
        string host,
        string password,
        string? database,
        CancellationToken ct = default)
    {
        var cleanUser = SanitizeIdentifier(username);
        var cleanHost = string.IsNullOrWhiteSpace(host)
            ? "localhost"
            : new string(host.Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '%' or ':').ToArray());
        if (string.IsNullOrWhiteSpace(cleanHost)) cleanHost = "localhost";

        var escapedUser = EscapeSqlLiteral(cleanUser);
        var escapedHost = EscapeSqlLiteral(cleanHost);
        var escapedPass = EscapeSqlLiteral(password ?? string.Empty);

        var target = string.IsNullOrWhiteSpace(database) || database == "*"
            ? "*.*"
            : $"`{SanitizeIdentifier(database)}`.*";

        var sql = $"""
            CREATE USER IF NOT EXISTS '{escapedUser}'@'{escapedHost}' IDENTIFIED BY '{escapedPass}';
            ALTER USER '{escapedUser}'@'{escapedHost}' IDENTIFIED BY '{escapedPass}';
            GRANT ALL PRIVILEGES ON {target} TO '{escapedUser}'@'{escapedHost}';
            FLUSH PRIVILEGES;
            """;

        await ExecuteMysqlSqlAsync(sql, ct);
    }

    private static string SanitizeIdentifier(string value)
    {
        var clean = new string((value ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        if (string.IsNullOrWhiteSpace(clean))
        {
            throw new InvalidOperationException("Identifier must contain letters, digits, or underscores.");
        }
        return clean;
    }

    private static string EscapeSqlLiteral(string value) =>
        value.Replace("\\", "\\\\").Replace("'", "\\'");

    private async Task StartMysqlAsync(StackConfig config, InstalledRuntime mysql, Action<string>? log, CancellationToken ct)
    {
        if (ReadAlivePid("mysql.pid", "mysqld").HasValue)
        {
            log?.Invoke($"MySQL ({mysql.Version}) is already running on port {config.Ports.MysqlPort}.");
            return;
        }

        var dataDir = _paths.GetMysqlDataDir(mysql.Version);
        var sysDbMarker = Path.Combine(dataDir, "mysql");
        if (!Directory.Exists(sysDbMarker))
        {
            log?.Invoke($"Initializing MySQL {mysql.Version} data directory...");
            Directory.CreateDirectory(dataDir);
            var initPsi = CreateIsolatedProcessStartInfo(mysql.ExecutablePath, mysql.InstallPath, redirectStreams: true);
            initPsi.ArgumentList.Add($"--defaults-file={_configGen.MyIniPath}");
            initPsi.ArgumentList.Add("--initialize-insecure");
            initPsi.ArgumentList.Add($"--basedir={mysql.InstallPath}");
            initPsi.ArgumentList.Add($"--datadir={dataDir}");

            using var initProc = Process.Start(initPsi)
                ?? throw new InvalidOperationException("Failed to start mysqld --initialize-insecure.");
            var err = await initProc.StandardError.ReadToEndAsync(ct);
            await initProc.WaitForExitAsync(ct);
            if (initProc.ExitCode != 0)
            {
                throw new InvalidOperationException($"MySQL initialization failed: {err}");
            }
        }

        log?.Invoke($"Starting MySQL {mysql.Version} on 127.0.0.1:{config.Ports.MysqlPort}...");
        var psi = CreateIsolatedProcessStartInfo(mysql.ExecutablePath, mysql.InstallPath, redirectStreams: false);
        psi.ArgumentList.Add($"--defaults-file={_configGen.MyIniPath}");

        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start mysqld.");
        WritePid("mysql.pid", proc.Id);

        await WaitForPortAsync(config.Ports.MysqlPort, "MySQL", proc, TimeSpan.FromSeconds(25), ct);
        log?.Invoke($"MySQL ready on port {config.Ports.MysqlPort}.");
    }

    private async Task StartFastCgiAsync(StackConfig config, InstalledRuntime php, Action<string>? log, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            if (ReadAlivePid("php-fcgi.pid", "php-cgi").HasValue)
            {
                log?.Invoke($"PHP FastCGI ({php.Version}) already running on port {config.Ports.FastCgiPort}.");
                return;
            }

            var cgiExe = Path.Combine(php.InstallPath, "php-cgi.exe");
            if (!File.Exists(cgiExe))
            {
                throw new FileNotFoundException($"php-cgi.exe not found in {php.InstallPath}");
            }

            log?.Invoke($"Starting PHP {php.Version} FastCGI on 127.0.0.1:{config.Ports.FastCgiPort}...");
            var psi = CreateIsolatedProcessStartInfo(cgiExe, php.InstallPath, redirectStreams: false);
            psi.Environment["PHPRC"] = _configGen.GetPhpIniDir(php);
            psi.Environment["PHP_FCGI_MAX_REQUESTS"] = "0";
            psi.ArgumentList.Add("-b");
            psi.ArgumentList.Add($"127.0.0.1:{config.Ports.FastCgiPort}");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(_configGen.GetPhpIniPath(php));

            var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start php-cgi.exe.");
            WritePid("php-fcgi.pid", proc.Id);
            await WaitForPortAsync(config.Ports.FastCgiPort, "PHP FastCGI", proc, TimeSpan.FromSeconds(10), ct);
        }
        else
        {
            if (ReadAlivePid("php-fpm.pid", "php-fpm").HasValue)
            {
                log?.Invoke($"PHP-FPM ({php.Version}) already running on port {config.Ports.FastCgiPort}.");
                return;
            }

            var fpmExe = Path.Combine(php.InstallPath, "bin", "php-fpm");
            if (!File.Exists(fpmExe))
            {
                fpmExe = Path.Combine(php.InstallPath, "php-fpm");
            }
            if (!File.Exists(fpmExe))
            {
                throw new FileNotFoundException($"php-fpm binary not found in {php.InstallPath}. Install the 'fpm' variant of PHP.");
            }

            log?.Invoke($"Starting PHP-FPM {php.Version} on 127.0.0.1:{config.Ports.FastCgiPort}...");
            var psi = CreateIsolatedProcessStartInfo(fpmExe, php.InstallPath, redirectStreams: false);
            psi.Environment["PHPRC"] = _configGen.GetPhpIniDir(php);
            psi.ArgumentList.Add("--nodaemonize");
            psi.ArgumentList.Add("--fpm-config");
            psi.ArgumentList.Add(_configGen.PhpFpmConfPath);
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(_configGen.GetPhpIniPath(php));

            var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start php-fpm.");
            WritePid("php-fpm.pid", proc.Id);
            await WaitForPortAsync(config.Ports.FastCgiPort, "PHP-FPM", proc, TimeSpan.FromSeconds(10), ct);
        }
    }

    private async Task StartNginxAsync(StackConfig config, InstalledRuntime nginx, Action<string>? log, CancellationToken ct)
    {
        if (ReadAlivePid("nginx.pid", "nginx").HasValue)
        {
            log?.Invoke($"Nginx ({nginx.Version}) is already running on port {config.Ports.HttpPort}.");
            return;
        }

        log?.Invoke($"Starting Nginx {nginx.Version} on http://localhost:{config.Ports.HttpPort} ...");
        var psi = CreateIsolatedProcessStartInfo(nginx.ExecutablePath, nginx.InstallPath, redirectStreams: false);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(_configGen.NginxConfPath);
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(nginx.InstallPath);

        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start nginx.");
        // Nginx may fork master/worker; wait for port then capture PID from nginx.pid if written
        await WaitForPortAsync(config.Ports.HttpPort, "Nginx", null, TimeSpan.FromSeconds(10), ct);
        if (!File.Exists(Path.Combine(_paths.PidsDir, "nginx.pid")) && !proc.HasExited)
        {
            WritePid("nginx.pid", proc.Id);
        }
        log?.Invoke($"Nginx ready at {PlatformInfo.FormatLocalHttpUrl(config.Ports.HttpPort)}");
    }

    private async Task StartApacheAsync(StackConfig config, InstalledRuntime apache, InstalledRuntime php, Action<string>? log, CancellationToken ct)
    {
        if (ReadAlivePid("httpd.pid", "httpd").HasValue)
        {
            log?.Invoke($"Apache ({apache.Version}) is already running on port {config.Ports.HttpPort}.");
            return;
        }

        log?.Invoke($"Starting Apache {apache.Version} on http://localhost:{config.Ports.HttpPort} ...");
        var psi = CreateIsolatedProcessStartInfo(apache.ExecutablePath, apache.InstallPath, redirectStreams: false);
        psi.Environment["PHPRC"] = _configGen.GetPhpIniDir(php);
        // Prepend PHP install dir so extensions like libcurl/libssh2/icu DLLs resolve from our PHP dir, never XAMPP
        var existingPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        psi.Environment["PATH"] = $"{php.InstallPath}{Path.PathSeparator}{Path.Combine(apache.InstallPath, "bin")}{Path.PathSeparator}{existingPath}";
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add(_configGen.HttpdConfPath);
        psi.ArgumentList.Add("-DFOREGROUND");

        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Apache httpd.");
        WritePid("httpd.pid", proc.Id);
        await WaitForPortAsync(config.Ports.HttpPort, "Apache", proc, TimeSpan.FromSeconds(12), ct);
        log?.Invoke($"Apache ready at {PlatformInfo.FormatLocalHttpUrl(config.Ports.HttpPort)}");
    }

    public InstalledRuntime? ResolvePhpForWebServer(StackConfig config)
    {
        var preferredVariant = (OperatingSystem.IsWindows(), config.WebServer) switch
        {
            (true, WebServerType.Apache) => "ts",
            (true, _) => "nts",
            (false, _) => "fpm"
        };
        return _runtimeManager.ResolveActive(RuntimeKind.Php, config.ActivePhpVersion, preferredVariant);
    }

    public InstalledRuntime? ResolveActiveWebServer(StackConfig config) => config.WebServer switch
    {
        WebServerType.Apache => _runtimeManager.ResolveActive(RuntimeKind.Apache, config.ActiveApacheVersion),
        WebServerType.Nginx => _runtimeManager.ResolveActive(RuntimeKind.Nginx, config.ActiveNginxVersion),
        _ => null
    };

    private static ProcessStartInfo CreateIsolatedProcessStartInfo(
        string executablePath,
        string workingDir,
        bool redirectStreams)
    {
        var psi = new ProcessStartInfo(executablePath)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = redirectStreams,
            RedirectStandardError = redirectStreams,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        return psi;
    }

    private static async Task WaitForPortAsync(int port, string name, Process? proc, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (proc is not null && proc.HasExited)
            {
                throw new InvalidOperationException($"{name} exited unexpectedly with code {proc.ExitCode}. Check logs/ for details.");
            }

            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync("127.0.0.1", port, ct);
                return;
            }
            catch
            {
                await Task.Delay(250, ct);
            }
        }

        throw new TimeoutException($"{name} did not open port {port} within {timeout.TotalSeconds:0}s.");
    }

    private void WritePid(string pidFileName, int pid)
    {
        Directory.CreateDirectory(_paths.PidsDir);
        File.WriteAllText(Path.Combine(_paths.PidsDir, pidFileName), pid.ToString());
    }

    private int? ReadAlivePid(string pidFileName, string expectedNameSubstring)
    {
        var path = Path.Combine(_paths.PidsDir, pidFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        if (!int.TryParse(File.ReadAllText(path).Trim(), out var pid))
        {
            return null;
        }

        try
        {
            var proc = Process.GetProcessById(pid);
            if (!proc.HasExited && proc.ProcessName.Contains(expectedNameSubstring, StringComparison.OrdinalIgnoreCase))
            {
                return pid;
            }
        }
        catch
        {
            // Process no longer exists
        }

        return null;
    }

    private async Task StopByPidFileAsync(
        string pidFileName,
        string displayName,
        Action<string>? log,
        Action? gracefulAction,
        CancellationToken ct)
    {
        var path = Path.Combine(_paths.PidsDir, pidFileName);
        if (!File.Exists(path))
        {
            return;
        }

        if (!int.TryParse(File.ReadAllText(path).Trim(), out var pid))
        {
            File.Delete(path);
            return;
        }

        try
        {
            var proc = Process.GetProcessById(pid);
            if (!proc.HasExited)
            {
                log?.Invoke($"Stopping {displayName} (PID {pid})...");
                gracefulAction?.Invoke();

                var waitDeadline = DateTime.UtcNow.AddSeconds(5);
                while (!proc.HasExited && DateTime.UtcNow < waitDeadline)
                {
                    await Task.Delay(200, ct);
                    proc.Refresh();
                }

                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    await proc.WaitForExitAsync(ct);
                }
            }
        }
        catch
        {
            // Already exited
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static void TryRunShortCommand(string exe, string args, IDictionary<string, string>? env = null)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            if (env is not null)
            {
                foreach (var kv in env)
                {
                    psi.Environment[kv.Key] = kv.Value;
                }
            }
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
        }
        catch
        {
            // Best effort graceful stop before Kill
        }
    }

    private static bool IsRunning(IReadOnlyList<ServiceStatus> statuses, string name) =>
        statuses.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && s.IsRunning);
}
