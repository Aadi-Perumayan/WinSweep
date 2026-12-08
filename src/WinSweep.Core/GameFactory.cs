namespace WinSweep.Core;

public static class Presets
{
    public const double EndlessDensity = 0.16;

    public static BoardPreset Get(Difficulty d) => d switch
    {
        Difficulty.Beginner     => new(9, 9, 10),
        Difficulty.Intermediate => new(16, 16, 40),
        Difficulty.Expert       => new(30, 16, 99),
        Difficulty.Extreme      => new(30, 24, 160),
        _ => throw new ArgumentException("Endless has no fixed preset.")
    };
}

public static class GameFactory
{
    public static IBoard Create(GameMode mode, Difficulty difficulty, int? seed = null)
    {
        bool casual = mode == GameMode.Casual;
        int s = seed ?? Random.Shared.Next();

        if (difficulty == Difficulty.Endless)
        {
            if (!casual) throw new ArgumentException("Endless is Casual-only.");
            return new InfiniteBoard(s, Presets.EndlessDensity, allowUndo: true);
        }

        var p = Presets.Get(difficulty);
        return new FixedBoard(p.Width, p.Height, p.Mines, s, allowUndo: casual);
    }
}