using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using PhpFigher.Core.Models;

namespace PhpFigher.Core.Services;

public sealed record DownloadProgress(long BytesReceived, long? TotalBytes, string Message);

public sealed class DownloadService
{
    private readonly HttpClient _http;

    public DownloadService(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _http = httpClient;
            return;
        }

        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.All
        };

        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(30)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (compatible; PhpFigher/1.0; +https://github.com/phpfigher/phpfigher)");
    }

    public async Task<string> GetStringAsync(string url, string? referer = null, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(referer))
        {
            req.Headers.Referrer = new Uri(referer);
        }

        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    public async Task<bool> UrlExistsAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task DownloadFileAsync(
        string url,
        string destinationPath,
        string? expectedSha256 = null,
        string? referer = null,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(referer))
        {
            req.Headers.Referrer = new Uri(referer);
        }

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength;
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
        {
            var buffer = new byte[81920];
            long received = 0;
            int read;
            var lastReport = Stopwatch.GetTimestamp();

            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                received += read;

                if (progress is not null && Stopwatch.GetElapsedTime(lastReport).TotalMilliseconds >= 250)
                {
                    progress.Report(new DownloadProgress(received, totalBytes, $"Downloading {Path.GetFileName(destinationPath)}"));
                    lastReport = Stopwatch.GetTimestamp();
                }
            }

            progress?.Report(new DownloadProgress(received, totalBytes, $"Downloaded {Path.GetFileName(destinationPath)}"));
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var actual = await ComputeSha256Async(destinationPath, ct);
            if (!actual.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(destinationPath);
                throw new InvalidDataException(
                    $"SHA256 mismatch for {Path.GetFileName(destinationPath)}. Expected {expectedSha256}, got {actual}.");
            }
        }
    }

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static async Task ExtractArchiveAsync(
        string archivePath,
        string destinationDir,
        string tempStageDir,
        CancellationToken ct = default)
    {
        if (Directory.Exists(tempStageDir))
        {
            Directory.Delete(tempStageDir, true);
        }
        Directory.CreateDirectory(tempStageDir);

        var lower = archivePath.ToLowerInvariant();
        if (lower.EndsWith(".zip"))
        {
            ZipFile.ExtractToDirectory(archivePath, tempStageDir, overwriteFiles: true);
        }
        else if (lower.EndsWith(".tar.gz") || lower.EndsWith(".tgz"))
        {
            await using var fs = File.OpenRead(archivePath);
            await using var gz = new GZipStream(fs, CompressionMode.Decompress);
            await TarFile.ExtractToDirectoryAsync(gz, tempStageDir, overwriteFiles: true, ct);
        }
        else if (lower.EndsWith(".tar.xz"))
        {
            var psi = new ProcessStartInfo("tar")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add("-xJf");
            psi.ArgumentList.Add(archivePath);
            psi.ArgumentList.Add("-C");
            psi.ArgumentList.Add(tempStageDir);

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start 'tar' to extract .tar.xz archive.");
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode != 0)
            {
                var err = await proc.StandardError.ReadToEndAsync(ct);
                throw new InvalidOperationException($"Failed to extract {archivePath}: {err}");
            }
        }
        else
        {
            throw new NotSupportedException($"Unsupported archive format: {archivePath}");
        }

        // Flatten single wrapper directory or Apache Lounge's Apache24 folder.
        var sourceDir = tempStageDir;
        var apache24 = Path.Combine(tempStageDir, "Apache24");
        if (Directory.Exists(apache24))
        {
            sourceDir = apache24;
        }
        else
        {
            var topFiles = Directory.GetFiles(tempStageDir);
            var topDirs = Directory.GetDirectories(tempStageDir);
            if (topFiles.Length == 0 && topDirs.Length == 1)
            {
                sourceDir = topDirs[0];
            }
        }

        if (Directory.Exists(destinationDir))
        {
            Directory.Delete(destinationDir, true);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destinationDir)!);

        try
        {
            Directory.Move(sourceDir, destinationDir);
        }
        catch (IOException)
        {
            CopyDirectory(sourceDir, destinationDir);
        }
        finally
        {
            if (Directory.Exists(tempStageDir))
            {
                Directory.Delete(tempStageDir, true);
            }
        }
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)));
        }
    }
}
