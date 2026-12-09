namespace WinSweep.Core;

public abstract class BoardBase : IBoard
{
    // Hidden cells are simply absent from the dictionary.
    private readonly Dictionary<Coord, CellState> _states = new();
    private readonly Stack<Move> _undo = new();
    private readonly bool _allowUndo;

    protected BoardBase(bool allowUndo) => _allowUndo = allowUndo;

    public GameStatus Status { get; private set; } = GameStatus.NotStarted;
    public int FlagCount { get; private set; }
    public int RevealedCount { get; private set; }
    public Coord? HitMine { get; private set; }
    public bool CanUndo => _allowUndo && _undo.Count > 0;
    public abstract bool IsInfinite { get; }

    public abstract bool InBounds(Coord c);
    public abstract bool IsMine(Coord c);
    protected abstract void PlaceMines(Coord firstClick);
    protected abstract void ClearMines();
    protected abstract bool IsCleared();
    /// <summary>Safety valve so a flood fill on an infinite board can never hang.</summary>
    protected virtual int MaxRevealPerMove => int.MaxValue;

    /// <summary>All non-hidden cells. Used when saving.</summary>
    protected IEnumerable<KeyValuePair<Coord, CellState>> StoredStates => _states;

    private bool IsOver => Status is GameStatus.Won or GameStatus.Lost;

    public CellState GetState(Coord c) =>
        _states.TryGetValue(c, out var s) ? s : CellState.Hidden;

    public IEnumerable<Coord> Neighbors(Coord c)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                var n = new Coord(c.X + dx, c.Y + dy);
                if (InBounds(n)) yield return n;
            }
    }

    public int AdjacentMines(Coord c) => Neighbors(c).Count(IsMine);

    /// <summary>Replaces the whole state (used when resuming a saved game). Undo history is cleared.</summary>
    protected void LoadState(IEnumerable<KeyValuePair<Coord, CellState>> states, GameStatus status, Coord? hitMine)
    {
        _states.Clear();
        _undo.Clear();
        FlagCount = 0;
        RevealedCount = 0;

        foreach (var (c, s) in states)
        {
            if (s == CellState.Hidden || !InBounds(c)) continue;
            _states[c] = s;
            if (s == CellState.Flagged) FlagCount++;
            else RevealedCount++;
        }

        Status = status;
        HitMine = hitMine;
    }

    // ---- Player actions ----

    public MoveResult Reveal(Coord c)
    {
        if (IsOver || !InBounds(c) || GetState(c) != CellState.Hidden)
            return MoveResult.None;

        var move = new Move(Status, HitMine);
        if (Status == GameStatus.NotStarted)
        {
            PlaceMines(c);
            Status = GameStatus.Playing;
        }

        var revealed = new List<Coord>();
        Dig(c, move, revealed);
        return Finish(move, revealed);
    }

    public MoveResult ToggleFlag(Coord c)
    {
        if (IsOver || !InBounds(c)) return MoveResult.None;
        var state = GetState(c);
        if (state == CellState.Revealed) return MoveResult.None;

        var move = new Move(Status, HitMine);
        SetState(c, state == CellState.Hidden ? CellState.Flagged : CellState.Hidden, move);
        if (_allowUndo) _undo.Push(move);
        return new MoveResult(true, Array.Empty<Coord>());
    }

    public MoveResult Chord(Coord c)
    {
        if (IsOver || GetState(c) != CellState.Revealed) return MoveResult.None;

        int number = AdjacentMines(c);
        if (number == 0) return MoveResult.None;

        int flags = Neighbors(c).Count(n => GetState(n) == CellState.Flagged);
        if (flags != number) return MoveResult.None;

        var targets = Neighbors(c).Where(n => GetState(n) == CellState.Hidden).ToList();
        if (targets.Count == 0) return MoveResult.None;

        var move = new Move(Status, HitMine);
        var revealed = new List<Coord>();
        foreach (var t in targets) Dig(t, move, revealed);
        return Finish(move, revealed);
    }

    public bool Undo()
    {
        if (!CanUndo) return false;

        var move = _undo.Pop();
        for (int i = move.Changes.Count - 1; i >= 0; i--)
            SetState(move.Changes[i].Coord, move.Changes[i].Previous, null);

        Status = move.PrevStatus;
        HitMine = move.PrevHitMine;
        if (move.PrevStatus == GameStatus.NotStarted) ClearMines(); // first dig undone: next first click is safe again
        return true;
    }

    // ---- Internals ----

    private void Dig(Coord start, Move move, List<Coord> revealed)
    {
        if (GetState(start) != CellState.Hidden) return; // may already be opened by an earlier flood in this chord

        SetState(start, CellState.Revealed, move);
        revealed.Add(start);

        if (IsMine(start))
        {
            Status = GameStatus.Lost;
            HitMine = start;
            return;
        }
        if (AdjacentMines(start) != 0) return;

        var queue = new Queue<Coord>();
        queue.Enqueue(start);
        while (queue.Count > 0 && revealed.Count < MaxRevealPerMove)
        {
            var cur = queue.Dequeue();
            foreach (var n in Neighbors(cur))
            {
                if (GetState(n) != CellState.Hidden) continue; // skips flagged and revealed
                SetState(n, CellState.Revealed, move);
                revealed.Add(n);
                if (AdjacentMines(n) == 0) queue.Enqueue(n);
            }
        }
    }

    private MoveResult Finish(Move move, List<Coord> revealed)
    {
        if (Status == GameStatus.Playing && IsCleared()) Status = GameStatus.Won;
        if (_allowUndo) _undo.Push(move);
        return new MoveResult(revealed.Count > 0, revealed);
    }

    private void SetState(Coord c, CellState next, Move? move)
    {
        var prev = GetState(c);
        if (prev == next) return;

        move?.Changes.Add((c, prev));

        if (prev == CellState.Flagged) FlagCount--;
        if (prev == CellState.Revealed) RevealedCount--;
        if (next == CellState.Flagged) FlagCount++;
        if (next == CellState.Revealed) RevealedCount++;

        if (next == CellState.Hidden) _states.Remove(c);
        else _states[c] = next;
    }

    private sealed record Move(GameStatus PrevStatus, Coord? PrevHitMine)
    {
        public List<(Coord Coord, CellState Previous)> Changes { get; } = new();
    }
}