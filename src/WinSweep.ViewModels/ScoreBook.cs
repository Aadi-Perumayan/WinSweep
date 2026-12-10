using WinSweep.Core;

namespace WinSweep.ViewModels;

public sealed class ScoreEntry
{
    public string Name { get; set; } = "Player";
    public double Seconds { get; set; }
    public DateTime Date { get; set; }
}

public sealed record ScoreRow(int Rank, string Name, string TimeText, string DateText);

public static class ScoreFormat
{
    // 62.5 -> "1:02.50"
    public static string Time(double seconds)
    {
        long cs = (long)Math.Round(seconds * 100);
        long m = cs / 6000;
        long s = (cs / 100) % 60;
        long c = cs % 100;
        return $"{m}:{s:00}.{c:00}";
    }
}

public sealed class ScoreBook
{
    public const int MaxEntries = 15;

    private readonly Dictionary<string, List<ScoreEntry>> _data;

    public ScoreBook(Dictionary<string, List<ScoreEntry>> backing)
    {
        _data = backing;

        // Clean whatever was loaded from disk: sort, drop junk, cap at 15.
        foreach (var key in _data.Keys.ToList())
        {
            _data[key] = (_data[key] ?? new List<ScoreEntry>())
                .Where(e => e != null && double.IsFinite(e.Seconds) && e.Seconds > 0)
                .OrderBy(e => e.Seconds)
                .Take(MaxEntries)
                .ToList();
        }
    }

    private List<ScoreEntry> ListFor(Difficulty d)
    {
        string key = d.ToString();
        if (!_data.TryGetValue(key, out var list))
        {
            list = new List<ScoreEntry>();
            _data[key] = list;
        }
        return list;
    }

    /// <summary>1-based rank this time would get, or 0 if it wouldn't make the top 15.</summary>
    public int RankFor(Difficulty d, double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0) return 0;
        var list = ListFor(d);
        int rank = list.Count(e => e.Seconds <= seconds) + 1; // ties go after existing entries
        return rank <= MaxEntries ? rank : 0;
    }

    /// <summary>Records the time if it qualifies. Rank 0 means it did not.</summary>
    public (ScoreEntry? Entry, int Rank) Add(Difficulty d, string name, double seconds, DateTime when)
    {
        int rank = RankFor(d, seconds);
        if (rank == 0) return (null, 0);

        var list = ListFor(d);
        var entry = new ScoreEntry { Name = name, Seconds = seconds, Date = when };
        list.Insert(rank - 1, entry);
        if (list.Count > MaxEntries) list.RemoveRange(MaxEntries, list.Count - MaxEntries);
        return (entry, rank);
    }

    public IReadOnlyList<ScoreRow> Rows(Difficulty d)
    {
        var list = ListFor(d);
        return list
            .Select((e, i) => new ScoreRow(i + 1, e.Name, ScoreFormat.Time(e.Seconds), e.Date.ToString("yyyy-MM-dd")))
            .ToList();
    }
}