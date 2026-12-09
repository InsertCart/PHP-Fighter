using System.Text;
using PhpFigher.Core.Models;

namespace PhpFigher.Core.Services;

public sealed class ConfigGenerator
{
    private readonly StackPaths _paths;

    public ConfigGenerator(StackPaths paths)
    {
        _paths = paths;
    }

    public string PhpIniPath => Path.Combine(_paths.ConfigDir, "php.ini");
    public string PhpFpmConfPath => Path.Combine(_paths.ConfigDir, "php-fpm.conf");
    public string MyIniPath => Path.Combine(_paths.ConfigDir, "my.ini");
    public string NginxConfPath => Path.Combine(_paths.ConfigDir, "nginx.conf");
    public string NginxVhostsPath => Path.Combine(_paths.ConfigDir, "nginx-vhosts.conf");
    public string HttpdConfPath => Path.Combine(_paths.ConfigDir, "httpd.conf");
    public string HttpdVhostsPath => Path.Combine(_paths.ConfigDir, "httpd-vhosts.conf");

    public string GetPhpIniDir(InstalledRuntime phpRuntime) =>
        Path.Combine(_paths.ConfigDir, "php", RuntimeManager.FormatVersionKey(phpRuntime.Version, phpRuntime.Variant));

    public string GetPhpIniPath(InstalledRuntime phpRuntime) =>
        Path.Combine(GetPhpIniDir(phpRuntime), "php.ini");

    public void EnsurePhpIni(StackConfig config, InstalledRuntime phpRuntime, bool overwrite = false)
    {
        var iniDir = GetPhpIniDir(phpRuntime);
        Directory.CreateDirectory(iniDir);
        Directory.CreateDirectory(_paths.LogsDir);

        var targetIni = GetPhpIniPath(phpRuntime);
        if (!File.Exists(targetIni) || overwrite)
        {
            var templatePath = new[]
            {
                Path.Combine(phpRuntime.InstallPath, "php.ini-development"),
                Path.Combine(phpRuntime.InstallPath, "php.ini-production")
            }.FirstOrDefault(File.Exists);

            var sb = new StringBuilder();
            if (templatePath is not null)
            {
                sb.AppendLine(File.ReadAllText(templatePath));
                sb.AppendLine();
            }

            sb.AppendLine("; === Managed by PHP-Fighter ===");
            sb.AppendLine("cgi.fix_pathinfo = 1");
            sb.AppendLine("date.timezone = UTC");
            sb.AppendLine("memory_limit = 256M");
            sb.AppendLine("upload_max_filesize = 64M");
            sb.AppendLine("post_max_size = 64M");
            sb.AppendLine("max_execution_time = 120");
            sb.AppendLine($"error_log = \"{PlatformInfo.ToUnixPath(Path.Combine(_paths.LogsDir, "php-error.log"))}\"");

            if (OperatingSystem.IsWindows())
            {
                var extDir = Path.Combine(phpRuntime.InstallPath, "ext");
                if (Directory.Exists(extDir))
                {
                    sb.AppendLine($"extension_dir = \"{PlatformInfo.ToUnixPath(extDir)}\"");
                    foreach (var ext in config.PhpExtensions.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var dllPath = Path.Combine(extDir, $"php_{ext}.dll");
                        if (File.Exists(dllPath))
                        {
                            sb.AppendLine($"extension = {ext}");
                        }
                    }
                }
            }

            File.WriteAllText(targetIni, sb.ToString());
        }

        if (!OperatingSystem.IsWindows())
        {
            GeneratePhpFpmConf(config);
        }
    }

    public void GeneratePhpIni(StackConfig config, InstalledRuntime phpRuntime) =>
        EnsurePhpIni(config, phpRuntime, overwrite: true);

    private void GeneratePhpFpmConf(StackConfig config)
    {
        var pidFile = PlatformInfo.ToUnixPath(Path.Combine(_paths.PidsDir, "php-fpm.pid"));
        var errLog = PlatformInfo.ToUnixPath(Path.Combine(_paths.LogsDir, "php-fpm-error.log"));
        var conf = $"""
            [global]
            pid = {pidFile}
            error_log = {errLog}
            daemonize = no

            [www]
            listen = 127.0.0.1:{config.Ports.FastCgiPort}
            pm = dynamic
            pm.max_children = 8
            pm.start_servers = 2
            pm.min_spare_servers = 1
            pm.max_spare_servers = 4
            """;
        File.WriteAllText(PhpFpmConfPath, conf);
    }

    public void GenerateMyIni(StackConfig config, InstalledRuntime mysqlRuntime)
    {
        Directory.CreateDirectory(_paths.ConfigDir);
        Directory.CreateDirectory(_paths.LogsDir);
        Directory.CreateDirectory(_paths.PidsDir);

        var dataDir = _paths.GetMysqlDataDir(mysqlRuntime.Version);
        Directory.CreateDirectory(dataDir);

        var socketLine = OperatingSystem.IsWindows()
            ? string.Empty
            : $"socket = \"{PlatformInfo.ToUnixPath(Path.Combine(_paths.PidsDir, "mysql.sock"))}\"";

        var ini = $"""
            [mysqld]
            port = {config.Ports.MysqlPort}
            bind-address = 127.0.0.1
            basedir = "{PlatformInfo.ToUnixPath(mysqlRuntime.InstallPath)}"
            datadir = "{PlatformInfo.ToUnixPath(dataDir)}"
            log-error = "{PlatformInfo.ToUnixPath(Path.Combine(_paths.LogsDir, "mysql-error.log"))}"
            pid-file = "{PlatformInfo.ToUnixPath(Path.Combine(_paths.PidsDir, "mysql.pid"))}"
            default_authentication_plugin = mysql_native_password
            {socketLine}

            [client]
            port = {config.Ports.MysqlPort}
            {socketLine}
            """;

        // MySQL 8.4/9.x deprecated default_authentication_plugin; omit it for >= 8.4
        if (Version.TryParse(mysqlRuntime.Version, out var parsed) &&
            (parsed.Major > 8 || (parsed.Major == 8 && parsed.Minor >= 4)))
        {
            ini = ini.Replace("default_authentication_plugin = mysql_native_password\r\n", string.Empty)
                     .Replace("default_authentication_plugin = mysql_native_password\n", string.Empty);
        }

        File.WriteAllText(MyIniPath, ini);
    }

    public void GenerateNginxConf(StackConfig config, InstalledRuntime nginxRuntime)
    {
        Directory.CreateDirectory(_paths.ConfigDir);
        Directory.CreateDirectory(_paths.LogsDir);
        Directory.CreateDirectory(_paths.PidsDir);

        var publicDir = _paths.ResolvePublicDir(config.PublicRoot);
        Directory.CreateDirectory(publicDir);

        var mimeTypesPath = EnsureNginxMimeTypes(nginxRuntime);
        var tempDir = PlatformInfo.ToUnixPath(Path.Combine(_paths.LogsDir, "nginx-temp"));
        Directory.CreateDirectory(Path.Combine(_paths.LogsDir, "nginx-temp"));

        var fastCgiBlock = BuildNginxFastCgiParams(config.Ports.FastCgiPort);
        var pmaBlock = File.Exists(Path.Combine(_paths.PhpMyAdminDir, "index.php"))
            ? $$"""

                    location = /phpmyadmin {
                        return 301 /phpmyadmin/;
                    }

                    location ^~ /phpmyadmin/ {
                        root "{{PlatformInfo.ToUnixPath(_paths.RuntimeDir)}}";
                        index index.php;

                        location ~ \.php$ {
                            try_files $uri =404;
                            {{fastCgiBlock}}
                        }
                    }
            """
            : string.Empty;

        EnsureVhostsFiles();

        var conf = $$"""
            worker_processes 1;
            pid "{{PlatformInfo.ToUnixPath(Path.Combine(_paths.PidsDir, "nginx.pid"))}}";
            error_log "{{PlatformInfo.ToUnixPath(Path.Combine(_paths.LogsDir, "nginx-error.log"))}}";

            events {
                worker_connections 1024;
            }

            http {
                include "{{PlatformInfo.ToUnixPath(mimeTypesPath)}}";
                default_type application/octet-stream;
                sendfile on;
                keepalive_timeout 65;
                client_max_body_size 64M;

                access_log "{{PlatformInfo.ToUnixPath(Path.Combine(_paths.LogsDir, "nginx-access.log"))}}";
                client_body_temp_path "{{tempDir}}/client_body";
                proxy_temp_path "{{tempDir}}/proxy";
                fastcgi_temp_path "{{tempDir}}/fastcgi";

                server {
                    listen {{config.Ports.HttpPort}};
                    server_name localhost;

                    root "{{PlatformInfo.ToUnixPath(publicDir)}}";
                    index index.php index.html index.htm;

                    location / {
                        try_files $uri $uri/ /index.php?$args;
                    }

                    location /wordpress/ {
                        try_files $uri $uri/ /wordpress/index.php?$args;
                    }
            {{pmaBlock}}

                    location ~ \.php$ {
                        try_files $uri =404;
                        {{fastCgiBlock}}
                    }
                }

                include "{{PlatformInfo.ToUnixPath(NginxVhostsPath)}}";
            }
            """;

        File.WriteAllText(NginxConfPath, conf);
    }

    public void EnsureVhostsFiles()
    {
        Directory.CreateDirectory(_paths.ConfigDir);

        if (!File.Exists(HttpdVhostsPath))
        {
            File.WriteAllText(HttpdVhostsPath, """
                # Apache Virtual Hosts managed by PHP-Fighter
                # Example:
                # <VirtualHost *:8080>
                #     ServerName mysite.test
                #     DocumentRoot "D:/sysfiles/phpfigher/public/mysite"
                #     <Directory "D:/sysfiles/phpfigher/public/mysite">
                #         Options Indexes FollowSymLinks
                #         AllowOverride All
                #         Require all granted
                #     </Directory>
                # </VirtualHost>
                """);
        }

        if (!File.Exists(NginxVhostsPath))
        {
            File.WriteAllText(NginxVhostsPath, """
                # Nginx Virtual Hosts managed by PHP-Fighter
                # Example:
                # server {
                #     listen 8080;
                #     server_name mysite.test;
                #     root "D:/sysfiles/phpfigher/public/mysite";
                #     index index.php index.html;
                #     location / { try_files $uri $uri/ /index.php?$args; }
                #     location ~ \.php$ {
                #         try_files $uri =404;
                #         fastcgi_pass 127.0.0.1:9000;
                #         fastcgi_index index.php;
                #         fastcgi_param SCRIPT_FILENAME $document_root$fastcgi_script_name;
                #         fastcgi_param QUERY_STRING $query_string;
                #         fastcgi_param REQUEST_METHOD $request_method;
                #         fastcgi_param CONTENT_TYPE $content_type;
                #         fastcgi_param CONTENT_LENGTH $content_length;
                #         fastcgi_param SCRIPT_NAME $fastcgi_script_name;
                #         fastcgi_param REQUEST_URI $request_uri;
                #         fastcgi_param DOCUMENT_URI $document_uri;
                #         fastcgi_param DOCUMENT_ROOT $document_root;
                #         fastcgi_param SERVER_PROTOCOL $server_protocol;
                #         fastcgi_param GATEWAY_INTERFACE CGI/1.1;
                #         fastcgi_param REDIRECT_STATUS 200;
                #     }
                # }
                """);
        }
    }

    public void AddVirtualHost(StackConfig config, string domain, string docRootPath)
    {
        EnsureVhostsFiles();
        var unixDocRoot = PlatformInfo.ToUnixPath(docRootPath);
        var fastCgiBlock = BuildNginxFastCgiParams(config.Ports.FastCgiPort);

        var apacheBlock = $"""

            <VirtualHost *:{config.Ports.HttpPort}>
                ServerName {domain}
                DocumentRoot "{unixDocRoot}"
                <Directory "{unixDocRoot}">
                    Options Indexes FollowSymLinks
                    AllowOverride All
                    Require all granted
                </Directory>
            </VirtualHost>
            """;

        var nginxBlock = $$"""

            server {
                listen {{config.Ports.HttpPort}};
                server_name {{domain}};
                root "{{unixDocRoot}}";
                index index.php index.html index.htm;

                location / {
                    try_files $uri $uri/ /index.php?$args;
                }

                location ~ \.php$ {
                    try_files $uri =404;
                    {{fastCgiBlock}}
                }
            }
            """;

        File.AppendAllText(HttpdVhostsPath, apacheBlock + Environment.NewLine);
        File.AppendAllText(NginxVhostsPath, nginxBlock + Environment.NewLine);
    }

    private static string BuildNginxFastCgiParams(int fastCgiPort) => $$"""
        fastcgi_pass 127.0.0.1:{{fastCgiPort}};
                        fastcgi_index index.php;
                        fastcgi_param SCRIPT_FILENAME $document_root$fastcgi_script_name;
                        fastcgi_param QUERY_STRING $query_string;
                        fastcgi_param REQUEST_METHOD $request_method;
                        fastcgi_param CONTENT_TYPE $content_type;
                        fastcgi_param CONTENT_LENGTH $content_length;
                        fastcgi_param SCRIPT_NAME $fastcgi_script_name;
                        fastcgi_param REQUEST_URI $request_uri;
                        fastcgi_param DOCUMENT_URI $document_uri;
                        fastcgi_param DOCUMENT_ROOT $document_root;
                        fastcgi_param SERVER_PROTOCOL $server_protocol;
                        fastcgi_param REQUEST_SCHEME $scheme;
                        fastcgi_param HTTPS $https if_not_empty;
                        fastcgi_param GATEWAY_INTERFACE CGI/1.1;
                        fastcgi_param SERVER_SOFTWARE nginx/$nginx_version;
                        fastcgi_param REMOTE_ADDR $remote_addr;
                        fastcgi_param REMOTE_PORT $remote_port;
                        fastcgi_param SERVER_ADDR $server_addr;
                        fastcgi_param SERVER_PORT $server_port;
                        fastcgi_param SERVER_NAME $server_name;
                        fastcgi_param REDIRECT_STATUS 200;
        """;

    public void GeneratePhpMyAdminConfig(StackConfig config)
    {
        if (!File.Exists(Path.Combine(_paths.PhpMyAdminDir, "index.php")))
        {
            return;
        }

        Directory.CreateDirectory(_paths.ConfigDir);
        var pmaTmp = Path.Combine(_paths.LogsDir, "pma-tmp");
        Directory.CreateDirectory(pmaTmp);

        var secretFile = Path.Combine(_paths.ConfigDir, "pma-secret.txt");
        string secret;
        if (File.Exists(secretFile))
        {
            secret = File.ReadAllText(secretFile).Trim();
        }
        else
        {
            secret = Guid.NewGuid().ToString("N");
            File.WriteAllText(secretFile, secret);
        }

        var cfgPhp = $"""
            <?php
            declare(strict_types=1);
            error_reporting(E_ALL & ~E_DEPRECATED & ~E_NOTICE);

            $cfg['blowfish_secret'] = '{secret}';
            $i = 1;
            $cfg['Servers'][$i]['auth_type'] = 'cookie';
            $cfg['Servers'][$i]['host'] = '127.0.0.1';
            $cfg['Servers'][$i]['port'] = '{config.Ports.MysqlPort}';
            $cfg['Servers'][$i]['compress'] = false;
            $cfg['Servers'][$i]['AllowNoPassword'] = true;
            $cfg['TempDir'] = '{PlatformInfo.ToUnixPath(pmaTmp)}';
            $cfg['UploadDir'] = '';
            $cfg['SaveDir'] = '';
            """;

        File.WriteAllText(Path.Combine(_paths.PhpMyAdminDir, "config.inc.php"), cfgPhp);
    }

    public bool GenerateHttpdConf(
        StackConfig config,
        InstalledRuntime apacheRuntime,
        InstalledRuntime? phpRuntime,
        out bool usesFastCgiProxy)
    {
        Directory.CreateDirectory(_paths.ConfigDir);
        Directory.CreateDirectory(_paths.LogsDir);
        Directory.CreateDirectory(_paths.PidsDir);

        var publicDir = _paths.ResolvePublicDir(config.PublicRoot);
        Directory.CreateDirectory(publicDir);

        var srvRoot = apacheRuntime.InstallPath;
        var modulesDir = FindApacheModulesDir(srvRoot);
        var mimeTypes = EnsureApacheMimeTypes(apacheRuntime);

        var sb = new StringBuilder();
        sb.AppendLine($"Define SRVROOT \"{PlatformInfo.ToUnixPath(srvRoot)}\"");
        sb.AppendLine("ServerRoot \"${SRVROOT}\"");
        sb.AppendLine($"Listen {config.Ports.HttpPort}");
        sb.AppendLine($"ServerName localhost:{config.Ports.HttpPort}");
        sb.AppendLine($"PidFile \"{PlatformInfo.ToUnixPath(Path.Combine(_paths.PidsDir, "httpd.pid"))}\"");
        sb.AppendLine($"ErrorLog \"{PlatformInfo.ToUnixPath(Path.Combine(_paths.LogsDir, "apache-error.log"))}\"");
        sb.AppendLine("LogLevel warn");

        if (!OperatingSystem.IsWindows())
        {
            foreach (var mpm in new[] { "mod_mpm_event.so", "mod_mpm_prefork.so", "mod_mpm_worker.so" })
            {
                var mpmPath = Path.Combine(modulesDir, mpm);
                if (File.Exists(mpmPath))
                {
                    var sym = mpm.Replace(".so", "_module").Replace("mod_", string.Empty);
                    sb.AppendLine($"LoadModule {sym} \"{PlatformInfo.ToUnixPath(mpmPath)}\"");
                    break;
                }
            }
        }

        string[] candidateModules =
        [
            "mod_unixd.so",
            "mod_authz_core.so",
            "mod_authz_host.so",
            "mod_access_compat.so",
            "mod_dir.so",
            "mod_mime.so",
            "mod_log_config.so",
            "mod_env.so",
            "mod_headers.so",
            "mod_alias.so",
            "mod_rewrite.so"
        ];

        foreach (var mod in candidateModules)
        {
            var modPath = Path.Combine(modulesDir, mod);
            if (File.Exists(modPath))
            {
                var sym = mod.Replace(".so", "_module").Replace("mod_", string.Empty);
                // Apache symbol for mod_log_config is log_config_module; standard rule is mod_X -> X_module
                sb.AppendLine($"LoadModule {sym} \"{PlatformInfo.ToUnixPath(modPath)}\"");
            }
        }

        sb.AppendLine($"TypesConfig \"{PlatformInfo.ToUnixPath(mimeTypes)}\"");
        sb.AppendLine("DirectoryIndex index.php index.html");
        sb.AppendLine($"DocumentRoot \"{PlatformInfo.ToUnixPath(publicDir)}\"");
        sb.AppendLine($"<Directory \"{PlatformInfo.ToUnixPath(publicDir)}\">");
        sb.AppendLine("    Options Indexes FollowSymLinks");
        sb.AppendLine("    AllowOverride All");
        sb.AppendLine("    Require all granted");
        sb.AppendLine("</Directory>");
        sb.AppendLine("<Files \".ht*\">");
        sb.AppendLine("    Require all denied");
        sb.AppendLine("</Files>");

        if (File.Exists(Path.Combine(_paths.PhpMyAdminDir, "index.php")))
        {
            var pmaUnix = PlatformInfo.ToUnixPath(_paths.PhpMyAdminDir);
            sb.AppendLine($"Alias /phpmyadmin \"{pmaUnix}\"");
            sb.AppendLine($"<Directory \"{pmaUnix}\">");
            sb.AppendLine("    Options Indexes FollowSymLinks");
            sb.AppendLine("    AllowOverride All");
            sb.AppendLine("    Require all granted");
            sb.AppendLine("</Directory>");
        }

        usesFastCgiProxy = false;
        if (phpRuntime is not null)
        {
            var modPhpDll = OperatingSystem.IsWindows()
                ? FindWindowsApachePhpModule(phpRuntime.InstallPath)
                : null;

            if (modPhpDll is not null)
            {
                sb.AppendLine($"LoadModule php_module \"{PlatformInfo.ToUnixPath(modPhpDll)}\"");
                sb.AppendLine($"PHPIniDir \"{PlatformInfo.ToUnixPath(GetPhpIniDir(phpRuntime))}\"");
                sb.AppendLine("AddHandler application/x-httpd-php .php");
            }
            else
            {
                var proxyMod = Path.Combine(modulesDir, "mod_proxy.so");
                var proxyFcgiMod = Path.Combine(modulesDir, "mod_proxy_fcgi.so");
                if (File.Exists(proxyMod) && File.Exists(proxyFcgiMod))
                {
                    sb.AppendLine($"LoadModule proxy_module \"{PlatformInfo.ToUnixPath(proxyMod)}\"");
                    sb.AppendLine($"LoadModule proxy_fcgi_module \"{PlatformInfo.ToUnixPath(proxyFcgiMod)}\"");
                    sb.AppendLine("<FilesMatch \\.php$>");
                    sb.AppendLine($"    SetHandler \"proxy:fcgi://127.0.0.1:{config.Ports.FastCgiPort}\"");
                    sb.AppendLine("</FilesMatch>");
                    usesFastCgiProxy = true;
                }
            }
        }

        EnsureVhostsFiles();
        sb.AppendLine($"IncludeOptional \"{PlatformInfo.ToUnixPath(HttpdVhostsPath)}\"");

        File.WriteAllText(HttpdConfPath, sb.ToString());
        return true;
    }

    private static string? FindWindowsApachePhpModule(string phpDir)
    {
        foreach (var name in new[] { "php8apache2_4.dll", "php7apache2_4.dll" })
        {
            var p = Path.Combine(phpDir, name);
            if (File.Exists(p))
            {
                return p;
            }
        }

        return null;
    }

    private static string FindApacheModulesDir(string apacheInstallPath)
    {
        string[] candidates =
        [
            Path.Combine(apacheInstallPath, "modules"),
            Path.Combine(apacheInstallPath, "libexec", "apache2"),
            "/usr/lib/apache2/modules",
            "/opt/homebrew/lib/httpd/modules"
        ];
        return candidates.FirstOrDefault(Directory.Exists) ?? Path.Combine(apacheInstallPath, "modules");
    }

    private string EnsureNginxMimeTypes(InstalledRuntime serverRuntime)
    {
        var serverMime = Path.Combine(serverRuntime.InstallPath, "conf", "mime.types");
        if (File.Exists(serverMime))
        {
            return serverMime;
        }

        var fallback = Path.Combine(_paths.ConfigDir, "nginx.mime.types");
        if (!File.Exists(fallback))
        {
            File.WriteAllText(fallback, """
                types {
                    text/html                             html htm shtml;
                    text/css                              css;
                    text/xml                              xml;
                    image/gif                             gif;
                    image/jpeg                            jpeg jpg;
                    application/javascript                js;
                    application/json                      json;
                    image/png                             png;
                    image/svg+xml                         svg svgz;
                    image/webp                            webp;
                    image/x-icon                          ico;
                    font/woff                             woff;
                    font/woff2                            woff2;
                    application/pdf                       pdf;
                    application/zip                       zip;
                }
                """);
        }

        return fallback;
    }

    private string EnsureApacheMimeTypes(InstalledRuntime serverRuntime)
    {
        var serverMime = Path.Combine(serverRuntime.InstallPath, "conf", "mime.types");
        if (File.Exists(serverMime))
        {
            return serverMime;
        }

        var fallback = Path.Combine(_paths.ConfigDir, "apache.mime.types");
        if (!File.Exists(fallback))
        {
            File.WriteAllText(fallback, """
                text/html html htm
                text/css css
                text/xml xml
                image/gif gif
                image/jpeg jpeg jpg
                application/javascript js
                application/json json
                image/png png
                image/svg+xml svg svgz
                image/webp webp
                image/x-icon ico
                font/woff woff
                font/woff2 woff2
                application/pdf pdf
                application/zip zip
                """);
        }

        return fallback;
    }
}
