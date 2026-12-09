using System.Text.Json;
using System.Text.RegularExpressions;
using PhpFigher.Core.Models;

namespace PhpFigher.Core.Services;

public sealed partial class CatalogService
{
    private readonly DownloadService _download;

    public CatalogService(DownloadService download)
    {
        _download = download;
    }

    public async Task<IReadOnlyList<PackageRelease>> GetPhpReleasesAsync(
        bool includeArchives = false,
        CancellationToken ct = default)
    {
        return PlatformInfo.CurrentOs switch
        {
            HostOs.Windows => await GetWindowsPhpReleasesAsync(includeArchives, ct),
            HostOs.MacOS or HostOs.Linux => await GetStaticPhpReleasesAsync(ct),
            _ => []
        };
    }

    public async Task<PackageRelease?> ResolvePhpReleaseAsync(
        string versionOrCycle,
        string? preferredVariant = null,
        CancellationToken ct = default)
    {
        var desiredVariant = preferredVariant ??
            (PlatformInfo.CurrentOs == HostOs.Windows ? "nts" : "fpm");

        var current = await GetPhpReleasesAsync(includeArchives: false, ct);
        var match = MatchPhp(current, versionOrCycle, desiredVariant);
        if (match is not null)
        {
            return match;
        }

        var archived = await GetPhpReleasesAsync(includeArchives: true, ct);
        return MatchPhp(archived, versionOrCycle, desiredVariant);
    }

    private static PackageRelease? MatchPhp(IEnumerable<PackageRelease> releases, string query, string desiredVariant)
    {
        var list = releases.ToList();
        return list.FirstOrDefault(r => r.Version.Equals(query, StringComparison.OrdinalIgnoreCase) &&
                                      r.Variant.Equals(desiredVariant, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(r => r.Version.StartsWith(query + ".", StringComparison.OrdinalIgnoreCase) &&
                                        r.Variant.Equals(desiredVariant, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(r => r.Version.Equals(query, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(r => r.Version.StartsWith(query + ".", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<IReadOnlyList<PackageRelease>> GetWindowsPhpReleasesAsync(
        bool includeArchives,
        CancellationToken ct)
    {
        const string baseUrl = "https://windows.php.net/downloads/releases/";
        var json = await _download.GetStringAsync(baseUrl + "releases.json", ct: ct);
        using var doc = JsonDocument.Parse(json);

        var results = new List<PackageRelease>();
        var archSuffix = PlatformInfo.IsArm64 ? "arm64" : "x64";

        foreach (var cycleProp in doc.RootElement.EnumerateObject())
        {
            if (!cycleProp.Value.TryGetProperty("version", out var verEl))
            {
                continue;
            }

            var version = verEl.GetString() ?? cycleProp.Name;
            foreach (var buildProp in cycleProp.Value.EnumerateObject())
            {
                if (buildProp.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var key = buildProp.Name; // e.g. ts-vs16-x64, nts-vs17-x64
                if (!key.EndsWith("-" + archSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!buildProp.Value.TryGetProperty("zip", out var zipObj))
                {
                    continue;
                }

                var path = zipObj.GetProperty("path").GetString();
                var sha256 = zipObj.TryGetProperty("sha256", out var shaEl) ? shaEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var variant = key.StartsWith("nts-", StringComparison.OrdinalIgnoreCase) ? "nts" : "ts";
                results.Add(new PackageRelease(
                    RuntimeKind.Php,
                    version,
                    variant,
                    baseUrl + path,
                    sha256,
                    ArchiveFormat.Zip,
                    path));
            }
        }

        if (includeArchives)
        {
            const string archivesUrl = "https://windows.php.net/downloads/releases/archives/";
            var html = await _download.GetStringAsync(archivesUrl, ct: ct);
            var seen = new HashSet<string>(results.Select(r => $"{r.Version}-{r.Variant}"), StringComparer.OrdinalIgnoreCase);

            foreach (Match m in WinPhpArchiveRegex().Matches(html))
            {
                var fileName = m.Value;
                var ver = m.Groups["ver"].Value;
                var isNts = m.Groups["nts"].Success;
                var variant = isNts ? "nts" : "ts";
                if (seen.Add($"{ver}-{variant}"))
                {
                    results.Add(new PackageRelease(
                        RuntimeKind.Php,
                        ver,
                        variant,
                        archivesUrl + fileName,
                        null,
                        ArchiveFormat.Zip,
                        fileName));
                }
            }
        }

        return results
            .OrderByDescending(r => ParseVersionSafe(r.Version))
            .ThenBy(r => r.Variant)
            .ToList();
    }

    private async Task<IReadOnlyList<PackageRelease>> GetStaticPhpReleasesAsync(CancellationToken ct)
    {
        const string indexUrl = "https://dl.static-php.dev/static-php-cli/common/";
        var html = await _download.GetStringAsync(indexUrl, ct: ct);

        var osPart = PlatformInfo.CurrentOs == HostOs.MacOS ? "macos" : "linux";
        var archPart = PlatformInfo.IsArm64 ? "aarch64" : "x86_64";

        var results = new List<PackageRelease>();
        foreach (Match m in StaticPhpRegex().Matches(html))
        {
            var ver = m.Groups["ver"].Value;
            var sapi = m.Groups["sapi"].Value; // cli or fpm
            var os = m.Groups["os"].Value;
            var arch = m.Groups["arch"].Value;

            if (!os.Equals(osPart, StringComparison.OrdinalIgnoreCase) ||
                !arch.Equals(archPart, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileName = $"php-{ver}-{sapi}-{os}-{arch}.tar.gz";
            results.Add(new PackageRelease(
                RuntimeKind.Php,
                ver,
                sapi,
                indexUrl + fileName,
                null,
                ArchiveFormat.TarGz,
                fileName));
        }

        return results
            .DistinctBy(r => (r.Version, r.Variant))
            .OrderByDescending(r => ParseVersionSafe(r.Version))
            .ToList();
    }

    public async Task<IReadOnlyList<PackageRelease>> GetMysqlReleasesAsync(CancellationToken ct = default)
    {
        var json = await _download.GetStringAsync("https://endoflife.date/api/mysql.json", ct: ct);
        using var doc = JsonDocument.Parse(json);

        var results = new List<PackageRelease>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var cycle = item.GetProperty("cycle").GetString();
            var latest = item.GetProperty("latest").GetString();
            var isLts = item.TryGetProperty("lts", out var ltsEl) && ltsEl.ValueKind == JsonValueKind.True;

            if (string.IsNullOrWhiteSpace(cycle) || string.IsNullOrWhiteSpace(latest))
            {
                continue;
            }

            // Skip non-standard innovation/calendar cycles if they don't carry binaries, or resolve only valid URLs
            var release = BuildMysqlRelease(cycle, latest, isLts);
            if (release is not null)
            {
                results.Add(release);
            }
        }

        return results;
    }

    public async Task<PackageRelease?> ResolveMysqlReleaseAsync(string versionOrCycle, CancellationToken ct = default)
    {
        var catalog = await GetMysqlReleasesAsync(ct);
        var exact = catalog.FirstOrDefault(r =>
            r.Version.Equals(versionOrCycle, StringComparison.OrdinalIgnoreCase));
        if (exact is not null && await _download.UrlExistsAsync(exact.DownloadUrl, ct))
        {
            return exact;
        }

        // Cycle match (e.g. "8.4" -> "8.4.13")
        var byCycle = catalog.FirstOrDefault(r =>
            r.Version.StartsWith(versionOrCycle + ".", StringComparison.OrdinalIgnoreCase));
        if (byCycle is not null && await _download.UrlExistsAsync(byCycle.DownloadUrl, ct))
        {
            return byCycle;
        }

        // Exact version fallback against MySQL CDN and Archives (e.g. "8.4.3" or "8.0.40")
        var parts = versionOrCycle.Split('.');
        if (parts.Length >= 2)
        {
            var cycle = $"{parts[0]}.{parts[1]}";
            foreach (var candidateUrl in GetMysqlCandidateUrls(cycle, versionOrCycle))
            {
                if (await _download.UrlExistsAsync(candidateUrl, ct))
                {
                    var fileName = Path.GetFileName(new Uri(candidateUrl).AbsolutePath);
                    var format = GetArchiveFormat(fileName);
                    return new PackageRelease(
                        RuntimeKind.Mysql,
                        versionOrCycle,
                        GetMysqlVariant(),
                        candidateUrl,
                        null,
                        format,
                        fileName);
                }
            }
        }

        return null;
    }

    private static PackageRelease? BuildMysqlRelease(string cycle, string version, bool isLts)
    {
        var fileName = $"mysql-{version}-{GetMysqlPlatformSuffix()}";
        var url = $"https://cdn.mysql.com/Downloads/MySQL-{cycle}/{fileName}";
        return new PackageRelease(
            RuntimeKind.Mysql,
            version,
            GetMysqlVariant(),
            url,
            null,
            GetArchiveFormat(fileName),
            fileName,
            isLts);
    }

    private static IEnumerable<string> GetMysqlCandidateUrls(string cycle, string version)
    {
        foreach (var suffix in GetMysqlPlatformSuffixCandidates())
        {
            var fileName = $"mysql-{version}-{suffix}";
            yield return $"https://cdn.mysql.com/Downloads/MySQL-{cycle}/{fileName}";
            yield return $"https://downloads.mysql.com/archives/get/p/23/file/{fileName}";
        }
    }

    private static string GetMysqlVariant() => PlatformInfo.CurrentOs switch
    {
        HostOs.Windows => "winx64",
        HostOs.MacOS => PlatformInfo.IsArm64 ? "macos-arm64" : "macos-x64",
        HostOs.Linux => PlatformInfo.IsArm64 ? "linux-arm64" : "linux-x64",
        _ => "unknown"
    };

    private static string GetMysqlPlatformSuffix() => GetMysqlPlatformSuffixCandidates().First();

    private static IEnumerable<string> GetMysqlPlatformSuffixCandidates() => PlatformInfo.CurrentOs switch
    {
        HostOs.Windows => ["winx64.zip"],
        HostOs.MacOS => PlatformInfo.IsArm64
            ? ["macos15-arm64.tar.gz", "macos14-arm64.tar.gz", "macos13-arm64.tar.gz"]
            : ["macos15-x86_64.tar.gz", "macos14-x86_64.tar.gz", "macos13-x86_64.tar.gz"],
        HostOs.Linux => PlatformInfo.IsArm64
            ? ["linux-glibc2.28-aarch64.tar.xz"]
            : ["linux-glibc2.28-x86_64.tar.xz"],
        _ => []
    };

    public async Task<IReadOnlyList<PackageRelease>> GetNginxReleasesAsync(CancellationToken ct = default)
    {
        if (PlatformInfo.CurrentOs != HostOs.Windows)
        {
            return [];
        }

        const string url = "https://nginx.org/en/download.html";
        var html = await _download.GetStringAsync(url, ct: ct);

        var results = new List<PackageRelease>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in NginxWinZipRegex().Matches(html))
        {
            var relPath = m.Value;
            var ver = m.Groups["ver"].Value;
            if (seen.Add(ver))
            {
                results.Add(new PackageRelease(
                    RuntimeKind.Nginx,
                    ver,
                    "win",
                    "https://nginx.org" + relPath,
                    null,
                    ArchiveFormat.Zip,
                    $"nginx-{ver}.zip"));
            }
        }

        return results.OrderByDescending(r => ParseVersionSafe(r.Version)).ToList();
    }

    public async Task<IReadOnlyList<PackageRelease>> GetApacheReleasesAsync(CancellationToken ct = default)
    {
        if (PlatformInfo.CurrentOs != HostOs.Windows)
        {
            return [];
        }

        const string url = "https://www.apachelounge.com/download/";
        var html = await _download.GetStringAsync(url, ct: ct);

        var archToken = PlatformInfo.IsArm64 ? "Win64" : "Win64";
        var results = new List<PackageRelease>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match m in ApacheLoungeRegex().Matches(html))
        {
            var relPath = m.Value;
            if (!relPath.Contains(archToken, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var ver = m.Groups["ver"].Value;
            var vs = m.Groups["vs"].Value.ToLowerInvariant();
            if (seen.Add($"{ver}-{vs}"))
            {
                results.Add(new PackageRelease(
                    RuntimeKind.Apache,
                    ver,
                    vs,
                    "https://www.apachelounge.com" + relPath,
                    null,
                    ArchiveFormat.Zip,
                    Path.GetFileName(relPath)));
            }
        }

        return results.OrderByDescending(r => ParseVersionSafe(r.Version)).ToList();
    }

    public async Task<(string Version, string DownloadUrl)> GetLatestWordPressAsync(CancellationToken ct = default)
    {
        try
        {
            var json = await _download.GetStringAsync("https://api.wordpress.org/core/version-check/1.7/", ct: ct);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("offers", out var offers) && offers.GetArrayLength() > 0)
            {
                var first = offers[0];
                var ver = first.TryGetProperty("version", out var v) ? v.GetString() : null;
                var url = first.TryGetProperty("download", out var d) ? d.GetString() : null;
                if (!string.IsNullOrWhiteSpace(ver) && !string.IsNullOrWhiteSpace(url))
                {
                    return (ver, url);
                }
            }
        }
        catch
        {
            // Fallback to wordpress.org/latest.zip if version-check API is unreachable
        }

        return ("latest", "https://wordpress.org/latest.zip");
    }

    public async Task<(string Version, string DownloadUrl, string? Sha256)> GetLatestPhpMyAdminAsync(CancellationToken ct = default)
    {
        var version = "5.2.3";
        try
        {
            var json = await _download.GetStringAsync("https://www.phpmyadmin.net/home_page/version.json", ct: ct);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("version", out var v) && !string.IsNullOrWhiteSpace(v.GetString()))
            {
                version = v.GetString()!;
            }
        }
        catch
        {
            // Fallback to known stable release
        }

        var url = $"https://files.phpmyadmin.net/phpMyAdmin/{version}/phpMyAdmin-{version}-all-languages.zip";
        string? sha256 = null;
        try
        {
            var shaText = await _download.GetStringAsync(url + ".sha256", ct: ct);
            var token = shaText.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (token is { Length: 64 })
            {
                sha256 = token;
            }
        }
        catch
        {
            // Optional checksum file
        }

        return (version, url, sha256);
    }

    private static ArchiveFormat GetArchiveFormat(string fileName)
    {
        if (fileName.EndsWith(".tar.xz", StringComparison.OrdinalIgnoreCase)) return ArchiveFormat.TarXz;
        if (fileName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)) return ArchiveFormat.TarGz;
        return ArchiveFormat.Zip;
    }

    private static Version ParseVersionSafe(string v) =>
        Version.TryParse(v, out var parsed) ? parsed : new Version(0, 0);

    [GeneratedRegex(@"php-(?<ver>\d+\.\d+\.\d+)(?<nts>-nts)?-Win32-v[sc]\d+-x64\.zip", RegexOptions.IgnoreCase)]
    private static partial Regex WinPhpArchiveRegex();

    [GeneratedRegex(@"php-(?<ver>\d+\.\d+\.\d+)-(?<sapi>cli|fpm)-(?<os>linux|macos)-(?<arch>x86_64|aarch64)\.tar\.gz", RegexOptions.IgnoreCase)]
    private static partial Regex StaticPhpRegex();

    [GeneratedRegex(@"/download/nginx-(?<ver>\d+\.\d+\.\d+)\.zip", RegexOptions.IgnoreCase)]
    private static partial Regex NginxWinZipRegex();

    [GeneratedRegex(@"/download/(?<vs>VS\d+)/binaries/httpd-(?<ver>\d+\.\d+\.\d+)-\d+-Win\d+-VS\d+\.zip", RegexOptions.IgnoreCase)]
    private static partial Regex ApacheLoungeRegex();
}
