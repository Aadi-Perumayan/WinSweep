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
        var mine = Enumerable.Range(0, 81).Select(i => new Coord(i % 9, i / 9)).First(fb.IsMine);
        vm.Dig(mine);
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
        var mine = Enumerable.Range(0, 81).Select(i => new Coord(i % 9, i / 9)).First(fb.IsMine);
        vm.Dig(mine);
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
}