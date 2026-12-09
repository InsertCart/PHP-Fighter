using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using PhpFigher.Core.Models;
using PhpFigher.Core.Services;

namespace PhpFigher.Tests;

public sealed class StackTests : IDisposable
{
    private readonly string _tempRoot;

    public StackTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"phpfigher-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, true);
        }
    }

    [Fact]
    public void ConfigStore_RoundTripsCustomPortsAndServer()
    {
        var paths = new StackPaths(_tempRoot);
        var store = new StackConfigStore(paths);

        var cfg = store.LoadOrCreate();
        cfg.WebServer = WebServerType.Apache;
        cfg.PublicRoot = "www";
        cfg.Ports.HttpPort = 8888;
        cfg.Ports.MysqlPort = 3308;
        store.Save(cfg);

        var reloaded = store.LoadOrCreate();
        Assert.Equal(WebServerType.Apache, reloaded.WebServer);
        Assert.Equal(8888, reloaded.Ports.HttpPort);
        Assert.Equal(3308, reloaded.Ports.MysqlPort);
        Assert.Equal(Path.Combine(_tempRoot, "www"), paths.ResolvePublicDir(reloaded.PublicRoot));
    }

    [Fact]
    public void PortManager_DetectsOccupiedPortAndSuggestsFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var busyPort = ((IPEndPoint)listener.LocalEndpoint).Port;

        Assert.False(PortManager.IsPortAvailable(busyPort));
        var suggested = PortManager.FindNextAvailablePort(busyPort);
        Assert.NotEqual(busyPort, suggested);
        Assert.True(PortManager.IsPortAvailable(suggested));
    }

    [Fact]
    public void ConfigGenerator_GeneratesNginxAndMysqlConfigsWithCustomPorts()
    {
        var paths = new StackPaths(_tempRoot);
        var gen = new ConfigGenerator(paths);

        var cfg = new StackConfig
        {
            PublicRoot = "public",
            Ports = new PortSettings { HttpPort = 8099, MysqlPort = 3309, FastCgiPort = 9009 }
        };

        var nginxRuntime = new InstalledRuntime(RuntimeKind.Nginx, "1.28.3", "win", Path.Combine(_tempRoot, "runtime", "nginx", "1.28.3"), "nginx");
        var mysqlRuntime = new InstalledRuntime(RuntimeKind.Mysql, "8.4.13", "winx64", Path.Combine(_tempRoot, "runtime", "mysql", "8.4.13"), "mysqld");

        gen.GenerateNginxConf(cfg, nginxRuntime);
        gen.GenerateMyIni(cfg, mysqlRuntime);

        var nginxText = File.ReadAllText(gen.NginxConfPath);
        Assert.Contains("listen 8099;", nginxText);
        Assert.Contains("fastcgi_pass 127.0.0.1:9009;", nginxText);
        Assert.Contains("try_files $uri $uri/ /index.php?$args;", nginxText);
        Assert.Contains("try_files $uri $uri/ /wordpress/index.php?$args;", nginxText);

        var myIniText = File.ReadAllText(gen.MyIniPath);
        Assert.Contains("port = 3309", myIniText);
        Assert.DoesNotContain("default_authentication_plugin", myIniText);
    }

    [Fact]
    public async Task ExtractArchive_FlattensSingleWrapperFolder()
    {
        var zipPath = Path.Combine(_tempRoot, "sample.zip");
        var stagingSrc = Path.Combine(_tempRoot, "src");
        var innerFolder = Path.Combine(stagingSrc, "mysql-8.4.13-winx64", "bin");
        Directory.CreateDirectory(innerFolder);
        File.WriteAllText(Path.Combine(innerFolder, "mysqld.exe"), "stub");

        ZipFile.CreateFromDirectory(stagingSrc, zipPath);

        var destDir = Path.Combine(_tempRoot, "dest");
        var tempStage = Path.Combine(_tempRoot, "stage");
        await DownloadService.ExtractArchiveAsync(zipPath, destDir, tempStage);

        Assert.True(File.Exists(Path.Combine(destDir, "bin", "mysqld.exe")));
        Assert.False(Directory.Exists(tempStage));
    }

    [Fact]
    public void ConfigGenerator_MountsPhpMyAdminWhenInstalled()
    {
        var paths = new StackPaths(_tempRoot);
        Directory.CreateDirectory(paths.PhpMyAdminDir);
        File.WriteAllText(Path.Combine(paths.PhpMyAdminDir, "index.php"), "<?php");

        var gen = new ConfigGenerator(paths);
        var cfg = new StackConfig { Ports = new PortSettings { HttpPort = 8080, MysqlPort = 3307, FastCgiPort = 9000 } };
        var nginx = new InstalledRuntime(RuntimeKind.Nginx, "1.28.3", "win", Path.Combine(_tempRoot, "runtime", "nginx", "1.28.3"), "nginx");

        gen.GeneratePhpMyAdminConfig(cfg);
        gen.GenerateNginxConf(cfg, nginx);

        var pmaInc = File.ReadAllText(Path.Combine(paths.PhpMyAdminDir, "config.inc.php"));
        Assert.Contains("$cfg['Servers'][$i]['port'] = '3307';", pmaInc);
        Assert.Contains("$cfg['Servers'][$i]['AllowNoPassword'] = true;", pmaInc);

        var nginxText = File.ReadAllText(gen.NginxConfPath);
        Assert.Contains("location ^~ /phpmyadmin/", nginxText);
    }

    [Fact]
    public void ConfigGenerator_PreservesPhpIniEditsAndIncludesVhosts()
    {
        var paths = new StackPaths(_tempRoot);
        var gen = new ConfigGenerator(paths);
        var cfg = new StackConfig { Ports = new PortSettings { HttpPort = 8080, FastCgiPort = 9000 } };
        var php = new InstalledRuntime(RuntimeKind.Php, "8.4.28", "ts", Path.Combine(_tempRoot, "runtime", "php", "8.4.28-ts"), "php.exe");

        gen.EnsurePhpIni(cfg, php);
        var iniPath = gen.GetPhpIniPath(php);
        Assert.True(File.Exists(iniPath));
        File.AppendAllText(iniPath, "\n; custom-user-setting = 1\n");

        // Subsequent EnsurePhpIni without overwrite must keep user edits
        gen.EnsurePhpIni(cfg, php, overwrite: false);
        Assert.Contains("custom-user-setting = 1", File.ReadAllText(iniPath));

        gen.AddVirtualHost(cfg, "mysite.test", Path.Combine(_tempRoot, "public", "mysite"));
        Assert.Contains("ServerName mysite.test", File.ReadAllText(gen.HttpdVhostsPath));
        Assert.Contains("server_name mysite.test;", File.ReadAllText(gen.NginxVhostsPath));
    }
}
