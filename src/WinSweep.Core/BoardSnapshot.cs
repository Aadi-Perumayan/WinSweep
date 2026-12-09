namespace WinSweep.Core;

/// <summary>Plain-data copy of a fixed board in progress. Serialises cleanly to JSON.</summary>
public sealed class BoardSnapshot
{
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Mine positions as y * Width + x.</summary>
    public List<int> MineCells { get; set; } = new();

    /// <summary>One char per cell, row by row: '.' hidden, 'F' flagged, 'R' revealed.</summary>
    public string Cells { get; set; } = "";
}