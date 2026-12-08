namespace WinSweep.Core;

public sealed class InfiniteBoard : BoardBase
{
    private readonly ulong _seed;
    private readonly double _density;
    private Coord? _safeOrigin;

    public override bool IsInfinite => true;

    public InfiniteBoard(long seed, double density, bool allowUndo) : base(allowUndo)
    {
        _seed = (ulong)seed;
        _density = density;
    }

    public override bool InBounds(Coord c) => true;
    protected override bool IsCleared() => false; // endless: no win
    protected override int MaxRevealPerMove => 20_000;

    protected override void PlaceMines(Coord first) => _safeOrigin = first;
    protected override void ClearMines() => _safeOrigin = null;

    public override bool IsMine(Coord c)
    {
        if (_safeOrigin is { } o && Math.Abs(c.X - o.X) <= 1 && Math.Abs(c.Y - o.Y) <= 1)
            return false;
        return Hash01(c) < _density;
    }

    // Deterministic per-cell random number in [0,1), based on SplitMix64.
    private double Hash01(Coord c)
    {
        ulong packed = ((ulong)(uint)c.X << 32) | (uint)c.Y;
        ulong h = Mix(_seed ^ Mix(packed));
        return (h >> 11) * (1.0 / (1UL << 53));
    }

    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}