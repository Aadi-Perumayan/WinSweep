namespace WinSweep.Core;

public sealed class FixedBoard : BoardBase
{
    private readonly HashSet<Coord> _mines = new();
    private readonly int _seed;

    public int Width { get; }
    public int Height { get; }
    public int MineCount { get; }
    public int MinesRemaining => MineCount - FlagCount;
    public override bool IsInfinite => false;

    public FixedBoard(int width, int height, int mines, int seed, bool allowUndo) : base(allowUndo)
    {
        if (mines > width * height - 9)
            throw new ArgumentException("Too many mines to guarantee a safe 3x3 start.");
        Width = width; Height = height; MineCount = mines; _seed = seed;
    }

    public override bool InBounds(Coord c) => c.X >= 0 && c.Y >= 0 && c.X < Width && c.Y < Height;
    public override bool IsMine(Coord c) => _mines.Contains(c);
    protected override bool IsCleared() => RevealedCount == Width * Height - MineCount;
    protected override void ClearMines() => _mines.Clear();

    protected override void PlaceMines(Coord first)
    {
        var candidates = new List<Coord>();
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (Math.Abs(x - first.X) > 1 || Math.Abs(y - first.Y) > 1)
                    candidates.Add(new Coord(x, y));

        // Partial Fisher-Yates shuffle: pick MineCount cells.
        var rng = new Random(_seed);
        for (int i = 0; i < MineCount; i++)
        {
            int j = rng.Next(i, candidates.Count);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            _mines.Add(candidates[i]);
        }
    }

    // ---- Save / resume ----

    /// <summary>Captures a game in progress. Undo history is not included.</summary>
    public BoardSnapshot ToSnapshot()
    {
        var cells = new char[Width * Height];
        Array.Fill(cells, '.');
        foreach (var (c, s) in StoredStates)
            cells[c.Y * Width + c.X] = s == CellState.Flagged ? 'F' : 'R';

        return new BoardSnapshot
        {
            Width = Width,
            Height = Height,
            Cells = new string(cells),
            MineCells = _mines.Select(m => m.Y * Width + m.X).OrderBy(i => i).ToList(),
        };
    }

    /// <summary>Rebuilds a board from a snapshot. Throws ArgumentException if the data is invalid.</summary>
    public static FixedBoard FromSnapshot(BoardSnapshot s, bool allowUndo)
    {
        if (s is null || s.MineCells is null || s.Cells is null)
            throw new ArgumentException("Snapshot is incomplete.");
        if (s.Width <= 0 || s.Height <= 0 || s.Cells.Length != s.Width * s.Height)
            throw new ArgumentException("Snapshot size does not match its cell data.");

        var board = new FixedBoard(s.Width, s.Height, s.MineCells.Count, 0, allowUndo);

        foreach (int i in s.MineCells)
        {
            if (i < 0 || i >= s.Cells.Length) throw new ArgumentException("Mine position out of range.");
            board._mines.Add(new Coord(i % s.Width, i / s.Width));
        }
        if (board._mines.Count != s.MineCells.Count)
            throw new ArgumentException("Duplicate mine positions.");

        var states = new List<KeyValuePair<Coord, CellState>>();
        for (int i = 0; i < s.Cells.Length; i++)
        {
            var c = new Coord(i % s.Width, i / s.Width);
            switch (s.Cells[i])
            {
                case '.': break;
                case 'F': states.Add(new(c, CellState.Flagged)); break;
                case 'R':
                    if (board._mines.Contains(c)) throw new ArgumentException("A revealed cell is a mine.");
                    states.Add(new(c, CellState.Revealed));
                    break;
                default: throw new ArgumentException("Unknown cell character.");
            }
        }

        board.LoadState(states, GameStatus.Playing, null);
        return board;
    }
}