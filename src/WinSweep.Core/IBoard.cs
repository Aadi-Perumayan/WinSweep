namespace WinSweep.Core;

public interface IBoard
{
    GameStatus Status { get; }
    int FlagCount { get; }
    int RevealedCount { get; }
    Coord? HitMine { get; }
    bool CanUndo { get; }
    bool IsInfinite { get; }

    bool InBounds(Coord c);
    CellState GetState(Coord c);
    IEnumerable<Coord> Neighbors(Coord c);
    int AdjacentMines(Coord c);

    /// <summary>Only show this to the player once the game is over.</summary>
    bool IsMine(Coord c);

    MoveResult Reveal(Coord c);
    MoveResult ToggleFlag(Coord c);
    MoveResult Chord(Coord c);
    bool Undo();
}