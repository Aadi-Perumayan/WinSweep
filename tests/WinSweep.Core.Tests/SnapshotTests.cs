using WinSweep.Core;
using WinSweep.ViewModels;
using Xunit;

namespace WinSweep.Core.Tests;

public class SnapshotTests
{
    private static IEnumerable<Coord> AllCells(FixedBoard b) =>
        from y in Enumerable.Range(0, b.Height)
        from x in Enumerable.Range(0, b.Width)
        select new Coord(x, y);

    [Fact]
    public void Snapshot_RoundTrip_PreservesEverything()
    {
        var b = new FixedBoard(16, 16, 40, 11, allowUndo: true);
        b.Reveal(new Coord(8, 8));
        b.ToggleFlag(AllCells(b).First(b.IsMine));

        var r = FixedBoard.FromSnapshot(b.ToSnapshot(), allowUndo: true);

        foreach (var c in AllCells(b))
        {
            Assert.Equal(b.GetState(c), r.GetState(c));
            Assert.Equal(b.IsMine(c), r.IsMine(c));
        }
        Assert.Equal(b.FlagCount, r.FlagCount);
        Assert.Equal(b.RevealedCount, r.RevealedCount);
        Assert.Equal(GameStatus.Playing, r.Status);
        Assert.False(r.CanUndo); // undo history is not saved
    }

    [Fact]
    public void RestoredBoard_CanBeFinishedAndWon()
    {
        var b = new FixedBoard(9, 9, 10, 4, allowUndo: false);
        b.Reveal(new Coord(4, 4));
        var r = FixedBoard.FromSnapshot(b.ToSnapshot(), allowUndo: false);

        foreach (var c in AllCells(r).Where(c => !r.IsMine(c))) r.Reveal(c);

        Assert.Equal(GameStatus.Won, r.Status);
    }

    [Fact]
    public void RestoredBoard_HittingAMine_Loses()
    {
        var b = new FixedBoard(9, 9, 10, 4, allowUndo: false);
        b.Reveal(new Coord(4, 4));
        var r = FixedBoard.FromSnapshot(b.ToSnapshot(), allowUndo: false);

        r.Reveal(AllCells(r).First(r.IsMine));

        Assert.Equal(GameStatus.Lost, r.Status);
    }

    [Fact]
    public void Snapshot_WithWrongCellCount_Throws()
    {
        var snap = new BoardSnapshot
        {
            Width = 9, Height = 9, Cells = "...",
            MineCells = new() { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 },
        };
        Assert.Throws<ArgumentException>(() => FixedBoard.FromSnapshot(snap, false));
    }

    [Fact]
    public void Snapshot_WithRevealedMine_Throws()
    {
        var b = new FixedBoard(9, 9, 10, 4, allowUndo: false);
        b.Reveal(new Coord(4, 4));
        var snap = b.ToSnapshot();

        int mine = snap.MineCells[0];
        snap.Cells = snap.Cells.Remove(mine, 1).Insert(mine, "R");

        Assert.Throws<ArgumentException>(() => FixedBoard.FromSnapshot(snap, false));
    }

    [Fact]
    public void StateStore_RoundTrip()
    {
        string dir = Path.Combine(Path.GetTempPath(), "winsweep-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StateStore(Path.Combine(dir, "state.json"));

            var b = new FixedBoard(9, 9, 10, 4, allowUndo: true);
            b.Reveal(new Coord(4, 4));
            var data = new SaveData
            {
                Theme = "Dark",
                Mode = GameMode.Casual,
                Difficulty = Difficulty.Beginner,
                ElapsedSeconds = 12.5,
                Game = b.ToSnapshot(),
                BestTimes = new() { ["Beginner"] = 42.5 },
            };

            store.Save(data);
            var loaded = store.Load();

            Assert.Equal("Dark", loaded.Theme);
            Assert.Equal(GameMode.Casual, loaded.Mode);
            Assert.Equal(12.5, loaded.ElapsedSeconds);
            Assert.Equal(42.5, loaded.BestTimes["Beginner"]);
            Assert.NotNull(loaded.Game);
            Assert.Equal(data.Game!.Cells, loaded.Game!.Cells);
            Assert.Equal(data.Game.MineCells, loaded.Game.MineCells);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void StateStore_CorruptFile_FallsBackToDefaults()
    {
        string dir = Path.Combine(Path.GetTempPath(), "winsweep-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "state.json");
            File.WriteAllText(path, "{ this is not json");

            var loaded = new StateStore(path).Load();

            Assert.Null(loaded.Game);
            Assert.Equal("System", loaded.Theme);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}