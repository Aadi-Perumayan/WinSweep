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
    [ObservableProperty] private string _winMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ElapsedText))]
    private TimeSpan _elapsed;

    public string ElapsedText => FormatTime(Elapsed);

    /// <summary>Standard-mode best times in seconds, keyed by difficulty name.</summary>
    public Dictionary<string, double> BestTimes { get; } = new();

    /// <summary>Raised after any change to the board. The renderer redraws or animates from it.</summary>
    public event Action<MoveResult>? Changed;

    public GameViewModel(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        Refresh();
    }

    public static string FormatTime(TimeSpan t) => t.TotalHours >= 1
        ? t.ToString(@"h\:mm\:ss")
        : t.ToString(@"mm\:ss");

    // ---- Game lifecycle ----

    public void NewGame(GameMode mode, Difficulty difficulty, int? seed = null)
    {
        Mode = mode;
        Difficulty = difficulty;
        Board = GameFactory.Create(mode, difficulty, seed);
        IsFlagMode = false;
        WinMessage = "";
        _running = false;
        _accumulated = TimeSpan.Zero;
        Refresh();
        Changed?.Invoke(MoveResult.None);
    }

    public void Restart() => NewGame(Mode, Difficulty);

    // ---- Save / resume ----

    /// <summary>The board to save, or null if there is nothing worth saving (not started, over, or Endless).</summary>
    public BoardSnapshot? CaptureGame() =>
        Board is FixedBoard fb && Status == GameStatus.Playing ? fb.ToSnapshot() : null;

    /// <summary>Resumes a saved game. Returns false (and changes nothing) if the snapshot is invalid.</summary>
    public bool Resume(GameMode mode, Difficulty difficulty, BoardSnapshot snapshot, TimeSpan elapsed)
    {
        if (difficulty == Difficulty.Endless || snapshot?.MineCells is null) return false;

        FixedBoard board;
        try
        {
            var preset = Presets.Get(difficulty);
            if (snapshot.Width != preset.Width || snapshot.Height != preset.Height ||
                snapshot.MineCells.Count != preset.Mines)
                return false;

            board = FixedBoard.FromSnapshot(snapshot, allowUndo: mode == GameMode.Casual);
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

        Mode = mode;
        Difficulty = difficulty;
        Board = board;
        IsFlagMode = false;
        WinMessage = "";
        _running = false;
        _accumulated = elapsed;
        Refresh();
        Changed?.Invoke(MoveResult.None);
        return true;
    }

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
        WinMessage = "";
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

        var before = Status;
        Refresh();
        if (before != GameStatus.Won && Status == GameStatus.Won) RecordWin();
        Changed?.Invoke(result);
    }

    private void RecordWin()
    {
        string message = $"You won in {ElapsedText}";

        // Best times are Standard-only.
        if (Mode == GameMode.Standard && Difficulty != Difficulty.Endless)
        {
            string key = Difficulty.ToString();
            double seconds = Elapsed.TotalSeconds;

            if (!BestTimes.TryGetValue(key, out double old) || seconds < old)
            {
                BestTimes[key] = seconds;
                message += " - new best!";
            }
            else
            {
                message += $" (best {FormatTime(TimeSpan.FromSeconds(old))})";
            }
        }

        WinMessage = message;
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