using System.Text.Json;
using PhpFigher.Core.Models;

namespace PhpFigher.Core.Services;

public sealed class StackConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly StackPaths _paths;

    public StackConfigStore(StackPaths paths)
    {
        _paths = paths;
    }

    public StackConfig LoadOrCreate()
    {
        if (!File.Exists(_paths.StackConfigPath))
        {
            var defaultConfig = new StackConfig();
            Save(defaultConfig);
            return defaultConfig;
        }

        var json = File.ReadAllText(_paths.StackConfigPath);
        return JsonSerializer.Deserialize<StackConfig>(json, JsonOptions) ?? new StackConfig();
    }

    public void Save(StackConfig config)
    {
        _paths.EnsureBaseDirectories(config.PublicRoot);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(_paths.StackConfigPath, json);
    }
}
