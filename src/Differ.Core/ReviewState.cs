using System.Text.Json;
using System.Text.Json.Serialization;

namespace Differ.Core;

public sealed class ReviewState
{
    public Dictionary<string, ReviewItemState> Items { get; init; } = new(StringComparer.Ordinal);
}

public sealed class ReviewItemState
{
    public bool Reviewed { get; set; }

    public string? Comment { get; set; }
}

public sealed class ReviewStateStore
{
    private const string StateDirectory = ".differreview";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // The comment report names the file its comments came from, so the layout lives
    // in one place and can be shown relative to the repo root.
    public static string GetRelativeStatePath(string stateSlug) =>
        Path.Combine(StateDirectory, $"{stateSlug}.json");

    public ReviewState Load(string repoRoot, string stateSlug = "state")
    {
        var path = GetStatePath(repoRoot, stateSlug);
        if (!File.Exists(path))
        {
            return new ReviewState();
        }

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<ReviewState>(json, JsonOptions) ?? new ReviewState();
    }

    public void Save(string repoRoot, ReviewState state, string stateSlug = "state")
    {
        var directory = Path.Combine(repoRoot, StateDirectory);
        Directory.CreateDirectory(directory);
        File.WriteAllText(GetStatePath(repoRoot, stateSlug), JsonSerializer.Serialize(state, JsonOptions));
    }

    private static string GetStatePath(string repoRoot, string stateSlug) =>
        Path.Combine(repoRoot, GetRelativeStatePath(stateSlug));
}
