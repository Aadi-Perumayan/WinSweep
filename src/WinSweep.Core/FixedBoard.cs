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
}