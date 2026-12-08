namespace WinSweep.Core;

public readonly record struct Coord(int X, int Y);

public enum CellState { Hidden, Flagged, Revealed }
public enum GameStatus { NotStarted, Playing, Won, Lost }
public enum GameMode { Standard, Casual }
public enum Difficulty { Beginner, Intermediate, Expert, Extreme, Endless }

public readonly record struct BoardPreset(int Width, int Height, int Mines);

/// <summary>Result of a player action. Revealed is in BFS order from the click.</summary>
public readonly record struct MoveResult(bool Changed, IReadOnlyList<Coord> Revealed)
{
    public static MoveResult None => new(false, Array.Empty<Coord>());
}