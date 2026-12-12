using System.Runtime.InteropServices;

namespace PhpFigher.Core.Services;

public enum HostOs
{
    Windows,
    MacOS,
    Linux
}

public static class PlatformInfo
{
    public static HostOs CurrentOs
    {
        get
        {
            if (OperatingSystem.IsWindows()) return HostOs.Windows;
            if (OperatingSystem.IsMacOS()) return HostOs.MacOS;
            return HostOs.Linux;
        }
    }

    public static bool IsArm64 => RuntimeInformation.OSArchitecture == Architecture.Arm64;

    public static string ArchString => IsArm64 ? "arm64" : "x64";

    public static string ExecutableExtension => OperatingSystem.IsWindows() ? ".exe" : string.Empty;

    public static string ToUnixPath(string path) => path.Replace('\\', '/');

    public static string FormatLocalHttpUrl(int port, string path = "")
    {
        var baseUrl = port == 80 ? "http://localhost" : $"http://localhost:{port}";
        if (string.IsNullOrWhiteSpace(path))
        {
            return baseUrl + "/";
        }

        return $"{baseUrl}/{path.TrimStart('/')}";
    }

    /// <summary>
    /// Checks whether the Windows Visual C++ 2015-2022/VS18 Redistributable (x64) runtime DLL is present.
    /// Always returns true on non-Windows platforms.
    /// </summary>
    public static bool HasWindowsVcRedist()
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        var sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return File.Exists(Path.Combine(sysDir, "vcruntime140.dll")) &&
               File.Exists(Path.Combine(sysDir, "vcruntime140_1.dll"));
    }
}
