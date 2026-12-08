using Microsoft.UI.Xaml.Controls;
using WinSweep.Core;

namespace WinSweep.App;

public sealed partial class MainPage : Page
{
    public MainPage()
    {
        InitializeComponent();

        // Smoke test: prove the Core project is wired up.
        var board = GameFactory.Create(GameMode.Casual, Difficulty.Beginner);
        board.Reveal(new Coord(4, 4));
        StatusText.Text = $"Core works: {board.RevealedCount} cells revealed, status {board.Status}";
    }
}