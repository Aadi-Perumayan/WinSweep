using WinSweep.Core;
using WinSweep.ViewModels;
using Xunit;

namespace WinSweep.Core.Tests;

public class ScoreBookTests
{
    private static ScoreBook NewBook() => new(new Dictionary<string, List<ScoreEntry>>());
    private static readonly DateTime Day = new(2025, 1, 1);

    [Fact]
    public void Sorted_fastest_first()
    {
        var book = NewBook();
        book.Add(Difficulty.Beginner, "A", 30, Day);
        book.Add(Difficulty.Beginner, "B", 10, Day);
        book.Add(Difficulty.Beginner, "C", 20, Day);

        var rows = book.Rows(Difficulty.Beginner);
        Assert.Equal(new[] { "0:10.00", "0:20.00", "0:30.00" }, rows.Select(r => r.TimeText).ToArray());
    }

    [Fact]
    public void Capped_at_15_and_slow_times_rejected()
    {
        var book = NewBook();
        for (int i = 0; i < 15; i++) book.Add(Difficulty.Beginner, "P", 10 + i, Day);

        var (entry, rank) = book.Add(Difficulty.Beginner, "Slow", 30, Day);

        Assert.Equal(0, rank);
        Assert.Null(entry);
        Assert.Equal(15, book.Rows(Difficulty.Beginner).Count);
    }

    [Fact]
    public void Faster_time_pushes_out_the_slowest()
    {
        var book = NewBook();
        for (int i = 0; i < 15; i++) book.Add(Difficulty.Beginner, "P", 10 + i, Day);

        var (_, rank) = book.Add(Difficulty.Beginner, "Fast", 5, Day);
        var rows = book.Rows(Difficulty.Beginner);

        Assert.Equal(1, rank);
        Assert.Equal(15, rows.Count);
        Assert.Equal("0:05.00", rows[0].TimeText);
        Assert.DoesNotContain(rows, r => r.TimeText == "0:24.00");
    }

    [Fact]
    public void Difficulties_are_independent_and_ties_rank_after()
    {
        var book = NewBook();
        book.Add(Difficulty.Beginner, "A", 10, Day);
        var (_, expertRank) = book.Add(Difficulty.Expert, "B", 50, Day);
        var (_, tieRank) = book.Add(Difficulty.Beginner, "C", 10, Day);

        Assert.Equal(1, expertRank);
        Assert.Equal(2, tieRank);
        Assert.Single(book.Rows(Difficulty.Expert));
    }

    [Fact]
    public void Time_format()
    {
        Assert.Equal("1:02.50", ScoreFormat.Time(62.5));
        Assert.Equal("0:05.00", ScoreFormat.Time(5.0));
    }
}