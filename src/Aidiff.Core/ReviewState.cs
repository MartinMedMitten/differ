using System.Text.Json;

namespace Aidiff.Core;

public sealed class ReviewState
{
    public Dictionary<string, ReviewItemState> Items { get; init; } = new(StringComparer.Ordinal);
}

public sealed class ReviewItemState
{
    public bool Reviewed { get; set; }
}

public sealed class ReviewStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public ReviewState Load(string repoRoot)
    {
        var path = GetStatePath(repoRoot);
        if (!File.Exists(path))
        {
            return new ReviewState();
        }

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<ReviewState>(json, JsonOptions) ?? new ReviewState();
    }

    public void Save(string repoRoot, ReviewState state)
    {
        var directory = Path.Combine(repoRoot, ".aidiffreview");
        Directory.CreateDirectory(directory);
        File.WriteAllText(GetStatePath(repoRoot), JsonSerializer.Serialize(state, JsonOptions));
    }

    private static string GetStatePath(string repoRoot) => Path.Combine(repoRoot, ".aidiffreview", "state.json");
}

