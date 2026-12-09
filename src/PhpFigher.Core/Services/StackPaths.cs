namespace PhpFigher.Core.Services;

/// <summary>
/// Resolves all portable directory locations relative to a single root directory.
/// </summary>
public sealed class StackPaths
{
    public string RootDir { get; }
    public string RuntimeDir => Path.Combine(RootDir, "runtime");
    public string DataDir => Path.Combine(RootDir, "data");
    public string ConfigDir => Path.Combine(RootDir, "config");
    public string LogsDir => Path.Combine(RootDir, "logs");
    public string TempDir => Path.Combine(RootDir, "runtime", ".tmp");
    public string PhpMyAdminDir => Path.Combine(RuntimeDir, "phpmyadmin");
    public string StackConfigPath => Path.Combine(ConfigDir, "stack.json");
    public string PidsDir => Path.Combine(LogsDir, "pids");

    public StackPaths(string rootDir)
    {
        RootDir = Path.GetFullPath(rootDir);
    }

    public static StackPaths Discover(string? explicitRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            return new StackPaths(explicitRoot);
        }

        var envRoot = Environment.GetEnvironmentVariable("PHPFIGHER_HOME");
        if (!string.IsNullOrWhiteSpace(envRoot))
        {
            return new StackPaths(envRoot);
        }

        // Prefer current directory if it looks like a workspace/portable root, else executable directory.
        var cwd = Directory.GetCurrentDirectory();
        if (File.Exists(Path.Combine(cwd, "PhpFigher.sln")) ||
            File.Exists(Path.Combine(cwd, "config", "stack.json")) ||
            Directory.Exists(Path.Combine(cwd, "runtime")))
        {
            return new StackPaths(cwd);
        }

        return new StackPaths(AppContext.BaseDirectory);
    }

    public void EnsureBaseDirectories(string publicRootSetting)
    {
        Directory.CreateDirectory(RuntimeDir);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(PidsDir);
        Directory.CreateDirectory(TempDir);
        Directory.CreateDirectory(ResolvePublicDir(publicRootSetting));
    }

    public string ResolvePublicDir(string publicRootSetting)
    {
        if (string.IsNullOrWhiteSpace(publicRootSetting))
        {
            return Path.Combine(RootDir, "public");
        }

        return Path.IsPathRooted(publicRootSetting)
            ? Path.GetFullPath(publicRootSetting)
            : Path.GetFullPath(Path.Combine(RootDir, publicRootSetting));
    }

    public string GetRuntimeInstallDir(Models.RuntimeKind kind, string version, string variant)
    {
        var kindFolder = kind.ToString().ToLowerInvariant();
        var folderName = string.IsNullOrWhiteSpace(variant) ? version : $"{version}-{variant}";
        return Path.Combine(RuntimeDir, kindFolder, folderName);
    }

    public string GetMysqlDataDir(string mysqlVersion) =>
        Path.Combine(DataDir, "mysql", mysqlVersion);
}
