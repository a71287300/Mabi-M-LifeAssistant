using System.IO;

namespace MabiLifeAssistant.Tests;

public sealed class ActivityHistoryTests
{
    [Fact]
    public void Append_and_load_round_trip_activity_details()
    {
        var path = Path.Combine(Path.GetTempPath(), "MabiLifeAssistantTests", Guid.NewGuid().ToString("N"), "history.json");
        try
        {
            var store = new MabiLifeAssistant.ActivityHistoryStore(path);
            var entry = MabiLifeAssistant.ActivityHistoryEntry.Start(
                "life",
                "自動生活",
                "採礦",
                "Mabinogi Mobile");
            entry.Complete("已暫停", "使用者停止流程。");

            Assert.True(store.Append(entry));

            var loaded = Assert.Single(store.Load());
            Assert.Equal("life", loaded.ModuleId);
            Assert.Equal("採礦", loaded.SkillName);
            Assert.Equal("已暫停", loaded.Outcome);
            Assert.Equal("使用者停止流程。", loaded.Detail);
            Assert.True(loaded.FinishedAt.HasValue);
        }
        finally
        {
            var directory = Directory.GetParent(path)?.FullName;
            if (directory is not null && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Corrupt_history_is_treated_as_empty()
    {
        var path = Path.Combine(Path.GetTempPath(), "MabiLifeAssistantTests", Guid.NewGuid().ToString("N"), "history.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ invalid json");

            var store = new MabiLifeAssistant.ActivityHistoryStore(path);

            Assert.Empty(store.Load());
        }
        finally
        {
            var directory = Directory.GetParent(path)?.FullName;
            if (directory is not null && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Save_keeps_only_the_latest_hundred_entries()
    {
        var path = Path.Combine(Path.GetTempPath(), "MabiLifeAssistantTests", Guid.NewGuid().ToString("N"), "history.json");
        try
        {
            var store = new MabiLifeAssistant.ActivityHistoryStore(path);
            var entries = Enumerable.Range(0, 120)
                .Select(index => new MabiLifeAssistant.ActivityHistoryEntry
                {
                    StartedAt = DateTimeOffset.UtcNow.AddMinutes(-index),
                    ActivityName = index.ToString()
                });

            Assert.True(store.Save(entries));
            Assert.Equal(100, store.Load().Count);
        }
        finally
        {
            var directory = Directory.GetParent(path)?.FullName;
            if (directory is not null && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
