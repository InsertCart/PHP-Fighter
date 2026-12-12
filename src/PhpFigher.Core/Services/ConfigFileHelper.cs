using System.Diagnostics;
using PhpFigher.Core.Models;

namespace PhpFigher.Core.Services;

public sealed record ConfigFileEntry(string Id, string Label, string Path);

public static class ConfigFileHelper
{
    public static List<ConfigFileEntry> BuildConfigFileList(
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

    public static void OpenPathOnHost(string targetPath, bool openFileInEditor)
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

    public static void OpenUrlInBrowser(string url)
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
            // Ignore in headless environments
        }
    }
}
