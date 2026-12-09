using System.Text.Json.Serialization;

namespace PhpFigher.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RuntimeKind
{
    Php,
    Mysql,
    Apache,
    Nginx
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ArchiveFormat
{
    Zip,
    TarGz,
    TarXz
}

public sealed record PackageRelease(
    RuntimeKind Kind,
    string Version,
    string Variant,
    string DownloadUrl,
    string? Sha256,
    ArchiveFormat ArchiveFormat,
    string FileName,
    bool IsLts = false);

public sealed record InstalledRuntime(
    RuntimeKind Kind,
    string Version,
    string Variant,
    string InstallPath,
    string ExecutablePath);

public sealed record ServiceStatus(
    string Name,
    bool IsRunning,
    int? ProcessId,
    int? Port,
    string? Version,
    string? Details = null);
