using WinSweep.Core;

namespace WinSweep.ViewModels;

/// <summary>Everything stored in state.json.</summary>
public sealed class SaveData
{
    public int Version { get; set; } = 1;
    public string Theme { get; set; } = "System";

    /// <summary>Board look: "Win11", "Win10" or "Flat". Separate from the Light/Dark theme.</summary>
    public string Look { get; set; } = "Win11";

    public GameMode Mode { get; set; } = GameMode.Standard;
    public Difficulty Difficulty { get; set; } = Difficulty.Beginner;
    public double ElapsedSeconds { get; set; }
    public BoardSnapshot? Game { get; set; }

    /// <summary>Standard-mode best times in seconds, keyed by difficulty name.</summary>
    public Dictionary<string, double> BestTimes { get; set; } = new();

    /// <summary>Top-15 Standard times per difficulty, keyed by difficulty name.</summary>
    public Dictionary<string, List<ScoreEntry>> Scores { get; set; } = new();

    /// <summary>The name used for new records. The end-of-game popup can change it.</summary>
    public string PlayerName { get; set; } = "Player";
}