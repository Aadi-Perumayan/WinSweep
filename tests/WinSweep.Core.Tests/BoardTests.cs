using WinSweep.Core;
using Xunit;

namespace WinSweep.Core.Tests;

public class BoardTests
{
    private static IEnumerable<Coord> AllCells(FixedBoard b) =>
        from y in Enumerable.Range(0, b.Height)
        from x in Enumerable.Range(0, b.Width)
        select new Coord(x, y);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 4)]
    [InlineData(8, 8)]
    public void FirstClick_IsAlwaysAnOpening(int x, int y)
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var b = new FixedBoard(9, 9, 10, seed, allowUndo: false);
            var click = new Coord(x, y);
            b.Reveal(click);

            Assert.Equal(0, b.AdjacentMines(click));
            Assert.False(b.IsMine(click));
            Assert.All(b.Neighbors(click), n => Assert.False(b.IsMine(n)));
            Assert.Equal(10, AllCells(b).Count(b.IsMine));
        }
    }

    [Fact]
    public void FlaggedCell_CannotBeRevealed_AndToggles()
    {
        var b = new FixedBoard(9, 9, 10, 1, false);
        var c = new Coord(2, 2);

        b.ToggleFlag(c);
        Assert.Equal(CellState.Flagged, b.GetState(c));
        Assert.False(b.Reveal(c).Changed);

        b.ToggleFlag(c);
        Assert.Equal(CellState.Hidden, b.GetState(c));
        Assert.Equal(0, b.FlagCount);
    }

    [Fact]
    public void RevealingEverysafeCell_Wins()
    {
        var b = new FixedBoard(9, 9, 10, 7, false);
        b.Reveal(new Coord(4, 4));
        foreach (var c in AllCells(b).Where(c => !b.IsMine(c)))
            b.Reveal(c);

        Assert.Equal(GameStatus.Won, b.Status);
    }

    [Fact]
    public void HittingMine_Loses_AndCasualUndoRevertsIt()
    {
        var b = new FixedBoard(9, 9, 10, 3, allowUndo: true);
        b.Reveal(new Coord(4, 4));
        var mine = AllCells(b).First(b.IsMine);

        b.Reveal(mine);
        Assert.Equal(GameStatus.Lost, b.Status);
        Assert.Equal(mine, b.HitMine);

        Assert.True(b.Undo());
        Assert.Equal(GameStatus.Playing, b.Status);
        Assert.Null(b.HitMine);
        Assert.Equal(CellState.Hidden, b.GetState(mine));
    }

    [Fact]
    public void Standard_HasNoUndo()
    {
        var b = new FixedBoard(9, 9, 10, 3, allowUndo: false);
        b.Reveal(new Coord(4, 4));
        Assert.False(b.CanUndo);
        Assert.False(b.Undo());
    }

    [Fact]
    public void UndoingFirstDig_MakesNextFirstClickSafeAgain()
    {
        var b = new FixedBoard(9, 9, 10, 5, allowUndo: true);
        b.Reveal(new Coord(0, 0));
        Assert.True(b.Undo());
        Assert.Equal(GameStatus.NotStarted, b.Status);
        Assert.Equal(0, b.RevealedCount);

        var click = new Coord(8, 8);
        b.Reveal(click);
        Assert.Equal(0, b.AdjacentMines(click));
        Assert.Equal(10, AllCells(b).Count(b.IsMine));
    }

    [Fact]
    public void Chord_WithMatchingFlags_RevealsRemainingNeighbors()
    {
        var b = new FixedBoard(16, 16, 40, 1, false);
        b.Reveal(new Coord(8, 8));

        var target = AllCells(b).First(c =>
            b.GetState(c) == CellState.Revealed &&
            b.AdjacentMines(c) > 0 &&
            b.Neighbors(c).Any(n => b.GetState(n) == CellState.Hidden && !b.IsMine(n)));

        foreach (var n in b.Neighbors(target).Where(b.IsMine))
            b.ToggleFlag(n);

        Assert.True(b.Chord(target).Changed);
        Assert.NotEqual(GameStatus.Lost, b.Status);
        Assert.All(b.Neighbors(target).Where(n => !b.IsMine(n)),
                   n => Assert.Equal(CellState.Revealed, b.GetState(n)));
    }

    [Fact]
    public void Chord_WithoutEnoughFlags_DoesNothing()
    {
        var b = new FixedBoard(16, 16, 40, 1, false);
        b.Reveal(new Coord(8, 8));
        var numbered = AllCells(b).First(c =>
            b.GetState(c) == CellState.Revealed && b.AdjacentMines(c) > 0);

        Assert.False(b.Chord(numbered).Changed);
    }

    // ---- Infinite board ----

    [Fact]
    public void Infinite_IsDeterministic_AndMatchesDensity()
    {
        var a = new InfiniteBoard(42, 0.16, false);
        var b = new InfiniteBoard(42, 0.16, false);

        int mines = 0;
        for (int y = -100; y < 100; y++)
            for (int x = -100; x < 100; x++)
            {
                var c = new Coord(x, y);
                Assert.Equal(a.IsMine(c), b.IsMine(c));
                if (a.IsMine(c)) mines++;
            }

        double density = mines / 40000.0;
        Assert.InRange(density, 0.15, 0.17);
    }

    [Fact]
    public void Infinite_FirstClickFarFromOrigin_IsSafeOpening()
    {
        var b = new InfiniteBoard(99, 0.16, true);
        var click = new Coord(123_456, -98_765);
        var r = b.Reveal(click);

        Assert.True(r.Changed);
        Assert.Equal(0, b.AdjacentMines(click));
        Assert.InRange(r.Revealed.Count, 9, 19_999); // at least the 3x3, and bounded
        Assert.Equal(GameStatus.Playing, b.Status);
    }
}