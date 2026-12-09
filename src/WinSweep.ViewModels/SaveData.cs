using WinSweep.Core;

namespace WinSweep.ViewModels;

/// <summary>Everything stored in state.json.</summary>
public sealed class SaveData
{
    public int Version { get; set; } = 1;
    public string Theme { get; set; } = "System";
    public GameMode Mode { get; set; } = GameMode.Standard;
    public Difficulty Difficulty { get; set; } = Difficulty.Beginner;
    public double ElapsedSeconds { get; set; }
    public BoardSnapshot? Game { get; set; }

    /// <summary>Standard-mode best times in seconds, keyed by difficulty name.</summary>
    public Dictionary<string, double> BestTimes { get; set; } = new();
}