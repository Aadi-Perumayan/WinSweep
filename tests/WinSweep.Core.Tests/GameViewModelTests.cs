using WinSweep.Core;
using WinSweep.ViewModels;
using Xunit;

namespace WinSweep.Core.Tests;

public class GameViewModelTests
{
    // A clock the test controls by hand.
    private sealed class FakeTime : TimeProvider
    {
        private long _ts;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _ts;
        public void Advance(TimeSpan t) => _ts += (long)t.TotalMilliseconds;
    }

    private static IEnumerable<Coord> Beginner() =>
        Enumerable.Range(0, 81).Select(i => new Coord(i % 9, i / 9));

    /// <summary>Starts a Beginner game, waits, then reveals every safe cell.</summary>
    private static void PlayToWin(GameViewModel vm, FakeTime clock, GameMode mode, int seed, int seconds)
    {
        vm.NewGame(mode, Difficulty.Beginner, seed);
        vm.Dig(new Coord(4, 4));
        clock.Advance(TimeSpan.FromSeconds(seconds));

        var fb = (FixedBoard)vm.Board;
        foreach (var c in Beginner().Where(c => !fb.IsMine(c))) vm.Dig(c);

        Assert.Equal(GameStatus.Won, vm.Status);
    }

    [Fact]
    public void Timer_DoesNotRunUntilFirstDig_ThenStopsOnLoss()
    {
        var clock = new FakeTime();
        var vm = new GameViewModel(clock);
        vm.NewGame(GameMode.Casual, Difficulty.Beginner, seed: 3);

        clock.Advance(TimeSpan.FromSeconds(5));
        vm.Tick();
        Assert.Equal(TimeSpan.Zero, vm.Elapsed);

        vm.Dig(new Coord(4, 4));
        clock.Advance(TimeSpan.FromSeconds(10));
        vm.Tick();
        Assert.Equal(TimeSpan.FromSeconds(10), vm.Elapsed);

        var fb = (FixedBoard)vm.Board;
        vm.Dig(Beginner().First(fb.IsMine));
        Assert.Equal(GameStatus.Lost, vm.Status);

        clock.Advance(TimeSpan.FromSeconds(30));
        vm.Tick();
        Assert.Equal(TimeSpan.FromSeconds(10), vm.Elapsed); // frozen
    }

    [Fact]
    public void CasualUndo_AfterLoss_ResumesTimer()
    {
        var clock = new FakeTime();
        var vm = new GameViewModel(clock);
        vm.NewGame(GameMode.Casual, Difficulty.Beginner, seed: 3);
        vm.Dig(new Coord(4, 4));

        var fb = (FixedBoard)vm.Board;
        vm.Dig(Beginner().First(fb.IsMine));
        vm.Undo();

        Assert.Equal(GameStatus.Playing, vm.Status);
        clock.Advance(TimeSpan.FromSeconds(4));
        vm.Tick();
        Assert.Equal(TimeSpan.FromSeconds(4), vm.Elapsed);
    }

    [Fact]
    public void FlagMode_MakesPrimaryClickPlaceAFlag()
    {
        var vm = new GameViewModel();
        vm.NewGame(GameMode.Standard, Difficulty.Beginner, seed: 1);
        vm.ToggleFlagMode();
        vm.Primary(new Coord(0, 0));

        Assert.Equal(CellState.Flagged, vm.Board.GetState(new Coord(0, 0)));
        Assert.Equal("9", vm.CounterText); // 10 mines minus 1 flag
    }

    [Fact]
    public void Resume_RestoresBoardAndContinuesTimer()
    {
        var clock = new FakeTime();
        var first = new GameViewModel(clock);
        first.NewGame(GameMode.Casual, Difficulty.Beginner, seed: 3);
        first.Dig(new Coord(4, 4));
        var snap = first.CaptureGame();
        Assert.NotNull(snap);

        var second = new GameViewModel(clock);
        Assert.True(second.Resume(GameMode.Casual, Difficulty.Beginner, snap!, TimeSpan.FromSeconds(30)));

        clock.Advance(TimeSpan.FromSeconds(5));
        second.Tick();

        Assert.Equal(TimeSpan.FromSeconds(35), second.Elapsed);
        Assert.Equal(GameStatus.Playing, second.Status);
        Assert.False(second.CanUndo);
        Assert.Equal(first.Board.RevealedCount, second.Board.RevealedCount);
    }

    [Fact]
    public void Resume_WithMismatchedDifficulty_IsRejected()
    {
        var vm = new GameViewModel();
        vm.NewGame(GameMode.Standard, Difficulty.Beginner, seed: 3);
        vm.Dig(new Coord(4, 4));
        var snap = vm.CaptureGame()!;

        var other = new GameViewModel();
        Assert.False(other.Resume(GameMode.Standard, Difficulty.Expert, snap, TimeSpan.Zero));
    }

    [Fact]
    public void CaptureGame_IsNullBeforeStartAndAfterGameEnds()
    {
        var clock = new FakeTime();
        var vm = new GameViewModel(clock);
        vm.NewGame(GameMode.Standard, Difficulty.Beginner, seed: 7);
        Assert.Null(vm.CaptureGame());

        PlayToWin(vm, clock, GameMode.Standard, seed: 7, seconds: 5);
        Assert.Null(vm.CaptureGame());
    }

    [Fact]
    public void StandardWin_RecordsBestTime_AndOnlyKeepsFasterOnes()
    {
        var clock = new FakeTime();
        var vm = new GameViewModel(clock);

        PlayToWin(vm, clock, GameMode.Standard, seed: 7, seconds: 42);
        Assert.Equal(42, vm.BestTimes["Beginner"]);
        Assert.Contains("new best", vm.WinMessage);

        PlayToWin(vm, clock, GameMode.Standard, seed: 8, seconds: 60);
        Assert.Equal(42, vm.BestTimes["Beginner"]);
        Assert.Contains("00:42", vm.WinMessage);
    }

    [Fact]
    public void CasualWin_DoesNotRecordBestTime()
    {
        var clock = new FakeTime();
        var vm = new GameViewModel(clock);

        PlayToWin(vm, clock, GameMode.Casual, seed: 7, seconds: 30);

        Assert.Empty(vm.BestTimes);
        Assert.StartsWith("You won in", vm.WinMessage);
    }
}