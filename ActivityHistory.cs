using System.Text.Json;
using System.IO;

namespace MabiLifeAssistant;

internal sealed class ActivityHistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ModuleId { get; set; } = string.Empty;
    public string ActivityName { get; set; } = string.Empty;
    public string SkillName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string Outcome { get; set; } = "進行中";
    public string Detail { get; set; } = string.Empty;

    public static ActivityHistoryEntry Start(
        string moduleId,
        string activityName,
        string skillName,
        string windowTitle) => new()
        {
            ModuleId = moduleId,
            ActivityName = activityName,
            SkillName = skillName,
            WindowTitle = windowTitle,
            StartedAt = DateTimeOffset.Now
        };

    public void Complete(string outcome, string detail)
    {
        FinishedAt = DateTimeOffset.Now;
        Outcome = outcome;
        Detail = detail;
    }

    public TimeSpan Duration => (FinishedAt ?? DateTimeOffset.Now) - StartedAt;
}

internal sealed record ActivityHistoryDisplayItem(
    string TimeText,
    string ActivityText,
    string WindowText,
    string OutcomeText,
    string DurationText);

internal sealed class ActivityHistoryStore
{
    private const int MaxEntries = 100;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public ActivityHistoryStore(string? path = null)
    {
        Path = path ?? DefaultPath;
    }

    public string Path { get; }

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MabiLifeAssistant",
        "activity-history.json");

    public IReadOnlyList<ActivityHistoryEntry> Load()
    {
        try
        {
            if (!File.Exists(Path))
                return Array.Empty<ActivityHistoryEntry>();

            var entries = JsonSerializer.Deserialize<List<ActivityHistoryEntry>>(
                File.ReadAllText(Path),
                JsonOptions);
            return entries is null
                ? Array.Empty<ActivityHistoryEntry>()
                : entries
                    .Where(entry => entry.StartedAt != default)
                    .OrderByDescending(entry => entry.StartedAt)
                    .Take(MaxEntries)
                    .ToArray();
        }
        catch (IOException)
        {
            return Array.Empty<ActivityHistoryEntry>();
        }
        catch (JsonException)
        {
            return Array.Empty<ActivityHistoryEntry>();
        }
    }

    public bool Append(ActivityHistoryEntry entry)
    {
        var entries = Load().ToList();
        entries.Insert(0, entry);
        return Save(entries);
    }

    public bool Save(IEnumerable<ActivityHistoryEntry> entries)
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var normalized = entries
                .Where(entry => entry.StartedAt != default)
                .OrderByDescending(entry => entry.StartedAt)
                .Take(MaxEntries)
                .ToArray();
            File.WriteAllText(Path, JsonSerializer.Serialize(normalized, JsonOptions));
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
