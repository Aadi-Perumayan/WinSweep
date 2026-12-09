using CommunityToolkit.Mvvm.ComponentModel;
using WinSweep.Core;

namespace WinSweep.ViewModels;

public sealed partial class GameViewModel : ObservableObject
{
    private readonly TimeProvider _time;
    private bool _running;
    private long _startStamp;
    private TimeSpan _accumulated;

    // [ObservableProperty] generates a public property (Board, Status, ...)
    // with change notification, from each private field below.
    [ObservableProperty] private IBoard _board = GameFactory.Create(GameMode.Standard, Difficulty.Beginner);
    [ObservableProperty] private GameMode _mode = GameMode.Standard;
    [ObservableProperty] private Difficulty _difficulty = Difficulty.Beginner;
    [ObservableProperty] private GameStatus _status = GameStatus.NotStarted;
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private bool _isFlagMode;
    [ObservableProperty] private string _counterText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ElapsedText))]
    private TimeSpan _elapsed;

    public string ElapsedText => Elapsed.TotalHours >= 1
        ? Elapsed.ToString(@"h\:mm\:ss")
        : Elapsed.ToString(@"mm\:ss");

    /// <summary>Raised after any change to the board. The renderer redraws or animates from it.</summary>
    public event Action<MoveResult>? Changed;

    public GameViewModel(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        Refresh();
    }

    // ---- Game lifecycle ----

    public void NewGame(GameMode mode, Difficulty difficulty, int? seed = null)
    {
        Mode = mode;
        Difficulty = difficulty;
        Board = GameFactory.Create(mode, difficulty, seed);
        IsFlagMode = false;
        _running = false;
        _accumulated = TimeSpan.Zero;
        Refresh();
        Changed?.Invoke(MoveResult.None);
    }

    public void Restart() => NewGame(Mode, Difficulty);

    // ---- Player actions (called by the UI) ----

    /// <summary>Left-click: dig, or chord if the cell is a revealed number. In flag mode it flags instead.</summary>
    public void Primary(Coord c)
    {
        if (IsFlagMode) { Flag(c); return; }
        if (Board.GetState(c) == CellState.Revealed) Chord(c);
        else Dig(c);
    }

    /// <summary>Spacebar: chord on a revealed cell, otherwise toggle a flag.</summary>
    public void Smart(Coord c)
    {
        if (Board.GetState(c) == CellState.Revealed) Chord(c);
        else Flag(c);
    }

    public void Dig(Coord c) => Apply(Board.Reveal(c));
    public void Flag(Coord c) => Apply(Board.ToggleFlag(c));
    public void Chord(Coord c) => Apply(Board.Chord(c));

    public void Undo()
    {
        if (!Board.Undo()) return;
        Refresh();
        Changed?.Invoke(MoveResult.None);
    }

    public void ToggleFlagMode() => IsFlagMode = !IsFlagMode;

    // ---- Timer ----

    /// <summary>The UI calls this a few times a second from its own timer.</summary>
    public void Tick()
    {
        Elapsed = _accumulated + (_running ? _time.GetElapsedTime(_startStamp) : TimeSpan.Zero);
    }

    private void SyncTimer()
    {
        bool shouldRun = Board.Status == GameStatus.Playing;
        if (shouldRun && !_running)
        {
            _startStamp = _time.GetTimestamp();
            _running = true;
        }
        else if (!shouldRun && _running)
        {
            _accumulated += _time.GetElapsedTime(_startStamp);
            _running = false;
        }
    }

    // ---- Internals ----

    private void Apply(MoveResult result)
    {
        if (!result.Changed) return;
        Refresh();
        Changed?.Invoke(result);
    }

    private void Refresh()
    {
        Status = Board.Status;
        CanUndo = Board.CanUndo;
        CounterText = Board is FixedBoard fb
            ? fb.MinesRemaining.ToString()
            : Board.FlagCount.ToString(); // Endless: flags placed
        SyncTimer();
        Tick();
    }
}