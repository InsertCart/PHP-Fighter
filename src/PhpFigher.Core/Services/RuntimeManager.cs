using System.Diagnostics;
using PhpFigher.Core.Models;

namespace PhpFigher.Core.Services;

public sealed class RuntimeManager
{
    private readonly StackPaths _paths;
    private readonly DownloadService _download;
    private readonly StackConfigStore _configStore;

    public RuntimeManager(StackPaths paths, DownloadService download, StackConfigStore configStore)
    {
        _paths = paths;
        _download = download;
        _configStore = configStore;
    }

    public async Task<InstalledRuntime> InstallAsync(
        PackageRelease release,
        bool setActive = true,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        var config = _configStore.LoadOrCreate();
        _paths.EnsureBaseDirectories(config.PublicRoot);

        var targetDir = _paths.GetRuntimeInstallDir(release.Kind, release.Version, release.Variant);
        var tempArchive = Path.Combine(_paths.TempDir, release.FileName);
        var stageDir = Path.Combine(_paths.TempDir, $"stage-{Guid.NewGuid():N}");

        var referer = release.Kind == RuntimeKind.Apache
            ? "https://www.apachelounge.com/download/"
            : null;

        await _download.DownloadFileAsync(
            release.DownloadUrl,
            tempArchive,
            release.Sha256,
            referer,
            progress,
            ct);

        progress?.Report(new DownloadProgress(0, null, $"Extracting {release.Kind} {release.Version}..."));
        await DownloadService.ExtractArchiveAsync(tempArchive, targetDir, stageDir, ct);
        if (File.Exists(tempArchive))
        {
            File.Delete(tempArchive);
        }

        if (!OperatingSystem.IsWindows())
        {
            await EnsureUnixExecutablePermissionsAsync(targetDir, ct);
        }

        var exePath = FindExecutableInDir(release.Kind, targetDir)
            ?? throw new FileNotFoundException($"Installed {release.Kind} {release.Version} in {targetDir}, but could not locate executable.");

        if (setActive)
        {
            var verKey = FormatVersionKey(release.Version, release.Variant);
            switch (release.Kind)
            {
                case RuntimeKind.Php:
                    config.ActivePhpVersion = verKey;
                    break;
                case RuntimeKind.Mysql:
                    config.ActiveMysqlVersion = verKey;
                    break;
                case RuntimeKind.Apache:
                    config.ActiveApacheVersion = verKey;
                    break;
                case RuntimeKind.Nginx:
                    config.ActiveNginxVersion = verKey;
                    break;
            }
            _configStore.Save(config);
        }

        return new InstalledRuntime(release.Kind, release.Version, release.Variant, targetDir, exePath);
    }

    public async Task<string> InstallWordPressAsync(
        string siteName = "wordpress",
        string? downloadUrl = null,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        var config = _configStore.LoadOrCreate();
        _paths.EnsureBaseDirectories(config.PublicRoot);

        var url = string.IsNullOrWhiteSpace(downloadUrl) ? "https://wordpress.org/latest.zip" : downloadUrl;
        var publicDir = _paths.ResolvePublicDir(config.PublicRoot);
        var targetSiteDir = Path.Combine(publicDir, siteName);
        var tempZip = Path.Combine(_paths.TempDir, $"wordpress-{Guid.NewGuid():N}.zip");
        var stageDir = Path.Combine(_paths.TempDir, $"wp-stage-{Guid.NewGuid():N}");

        await _download.DownloadFileAsync(
            url,
            tempZip,
            progress: progress,
            ct: ct);

        progress?.Report(new DownloadProgress(0, null, $"Extracting WordPress into public/{siteName}..."));
        await DownloadService.ExtractArchiveAsync(tempZip, targetSiteDir, stageDir, ct);
        if (File.Exists(tempZip))
        {
            File.Delete(tempZip);
        }

        return targetSiteDir;
    }

    public bool IsPhpMyAdminInstalled() =>
        File.Exists(Path.Combine(_paths.PhpMyAdminDir, "index.php"));

    public async Task<string> InstallPhpMyAdminAsync(
        string downloadUrl,
        string? sha256 = null,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        var config = _configStore.LoadOrCreate();
        _paths.EnsureBaseDirectories(config.PublicRoot);

        var tempZip = Path.Combine(_paths.TempDir, $"phpmyadmin-{Guid.NewGuid():N}.zip");
        var stageDir = Path.Combine(_paths.TempDir, $"pma-stage-{Guid.NewGuid():N}");

        await _download.DownloadFileAsync(downloadUrl, tempZip, sha256, progress: progress, ct: ct);
        progress?.Report(new DownloadProgress(0, null, "Extracting phpMyAdmin..."));
        await DownloadService.ExtractArchiveAsync(tempZip, _paths.PhpMyAdminDir, stageDir, ct);

        if (File.Exists(tempZip))
        {
            File.Delete(tempZip);
        }

        return _paths.PhpMyAdminDir;
    }

    public IReadOnlyList<InstalledRuntime> ListInstalled(RuntimeKind? filterKind = null)
    {
        var results = new List<InstalledRuntime>();
        var kinds = filterKind.HasValue
            ? [filterKind.Value]
            : Enum.GetValues<RuntimeKind>();

        foreach (var kind in kinds)
        {
            var kindDir = Path.Combine(_paths.RuntimeDir, kind.ToString().ToLowerInvariant());
            if (Directory.Exists(kindDir))
            {
                foreach (var dir in Directory.GetDirectories(kindDir).OrderBy(d => d))
                {
                    var exe = FindExecutableInDir(kind, dir);
                    if (exe is null)
                    {
                        continue;
                    }

                    var folderName = Path.GetFileName(dir);
                    var (version, variant) = ParseVersionFolder(folderName);
                    results.Add(new InstalledRuntime(kind, version, variant, dir, exe));
                }
            }

            // On macOS/Linux, also allow discovering preinstalled nginx/httpd in system paths as fallback.
            if (!OperatingSystem.IsWindows() &&
                (kind == RuntimeKind.Nginx || kind == RuntimeKind.Apache) &&
                results.All(r => r.Kind != kind))
            {
                var sysExe = FindSystemBinary(kind);
                if (sysExe is not null)
                {
                    results.Add(new InstalledRuntime(kind, "system", "native", Path.GetDirectoryName(sysExe)!, sysExe));
                }
            }
        }

        return results;
    }

    public InstalledRuntime? ResolveActive(RuntimeKind kind, string? configuredKey, string? preferredVariant = null)
    {
        var installed = ListInstalled(kind);
        if (installed.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(configuredKey))
        {
            var exact = installed.FirstOrDefault(r =>
                FormatVersionKey(r.Version, r.Variant).Equals(configuredKey, StringComparison.OrdinalIgnoreCase) ||
                r.Version.Equals(configuredKey, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
            {
                return exact;
            }
        }

        if (!string.IsNullOrWhiteSpace(preferredVariant))
        {
            var byVariant = installed.FirstOrDefault(r =>
                r.Variant.Equals(preferredVariant, StringComparison.OrdinalIgnoreCase));
            if (byVariant is not null)
            {
                return byVariant;
            }
        }

        return installed[0];
    }

    public static string FormatVersionKey(string version, string variant) =>
        string.IsNullOrWhiteSpace(variant) ? version : $"{version}-{variant}";

    private static (string version, string variant) ParseVersionFolder(string folderName)
    {
        var idx = folderName.IndexOf('-');
        return idx > 0
            ? (folderName[..idx], folderName[(idx + 1)..])
            : (folderName, string.Empty);
    }

    public static string? FindExecutableInDir(RuntimeKind kind, string dir)
    {
        string[] candidates = kind switch
        {
            RuntimeKind.Php => OperatingSystem.IsWindows()
                ? ["php.exe", "php-cgi.exe"]
                : ["bin/php", "bin/php-fpm", "php", "php-fpm"],
            RuntimeKind.Mysql => OperatingSystem.IsWindows()
                ? ["bin/mysqld.exe", "mysqld.exe"]
                : ["bin/mysqld", "mysqld"],
            RuntimeKind.Nginx => OperatingSystem.IsWindows()
                ? ["nginx.exe", "sbin/nginx.exe"]
                : ["sbin/nginx", "bin/nginx", "nginx"],
            RuntimeKind.Apache => OperatingSystem.IsWindows()
                ? ["bin/httpd.exe", "httpd.exe"]
                : ["bin/httpd", "sbin/httpd", "sbin/apache2", "httpd"],
            _ => []
        };

        foreach (var rel in candidates)
        {
            var full = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(full))
            {
                return full;
            }
        }

        return null;
    }

    private static string? FindSystemBinary(RuntimeKind kind)
    {
        string[] paths = kind switch
        {
            RuntimeKind.Nginx => ["/opt/homebrew/bin/nginx", "/usr/local/bin/nginx", "/usr/sbin/nginx", "/usr/bin/nginx"],
            RuntimeKind.Apache => ["/opt/homebrew/bin/httpd", "/usr/local/bin/httpd", "/usr/sbin/httpd", "/usr/sbin/apache2"],
            _ => []
        };

        return paths.FirstOrDefault(File.Exists);
    }

    private static async Task EnsureUnixExecutablePermissionsAsync(string targetDir, CancellationToken ct)
    {
        var binDirs = new[] { targetDir, Path.Combine(targetDir, "bin"), Path.Combine(targetDir, "sbin") };
        foreach (var dir in binDirs.Where(Directory.Exists))
        {
            foreach (var file in Directory.GetFiles(dir))
            {
                var psi = new ProcessStartInfo("chmod") { UseShellExecute = false };
                psi.ArgumentList.Add("+x");
                psi.ArgumentList.Add(file);
                using var proc = Process.Start(psi);
                if (proc is not null)
                {
                    await proc.WaitForExitAsync(ct);
                }
            }
        }
    }
}
