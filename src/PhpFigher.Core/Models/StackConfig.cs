using System.Text.Json.Serialization;

namespace PhpFigher.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WebServerType
{
    Apache,
    Nginx
}

public sealed class PortSettings
{
    public int HttpPort { get; set; } = OperatingSystem.IsWindows() ? 80 : 8080;
    public int HttpsPort { get; set; } = 8443;
    public int MysqlPort { get; set; } = 3307;
    public int FastCgiPort { get; set; } = 9000;
    public int DashboardPort { get; set; } = 9876;
}

public sealed class StackConfig
{
    public string PublicRoot { get; set; } = "public";
    public WebServerType WebServer { get; set; } = WebServerType.Nginx;
    public string? ActivePhpVersion { get; set; }
    public string? ActiveMysqlVersion { get; set; }
    public string? ActiveApacheVersion { get; set; }
    public string? ActiveNginxVersion { get; set; }
    public string? MysqlRootPassword { get; set; }
    public PortSettings Ports { get; set; } = new();
    public List<string> PhpExtensions { get; set; } =
    [
        "curl",
        "exif",
        "fileinfo",
        "gd",
        "intl",
        "mbstring",
        "mysqli",
        "openssl",
        "pdo_mysql",
        "zip"
    ];
}
