using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using WinSweep.Core;
using WinSweep.ViewModels;

namespace WinSweep.App;

public sealed partial class MainPage : Page
{
    // The page owns the ViewModel. XAML binds to it with {x:Bind Vm.Something}.
    public GameViewModel Vm { get; } = new();

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    public MainPage()
    {
        InitializeComponent();

        Board.Attach(Vm);
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Vm.Status)) UpdateMessage();
        };

        _timer.Tick += (_, _) => Vm.Tick();
        _timer.Start();

        Loaded += (_, _) => Board.Focus(FocusState.Programmatic);
    }

    private void StartNew()
    {
        // The combo box order matches the enum order: Standard/Casual and Beginner..Endless.
        var mode = (GameMode)ModeBox.SelectedIndex;
        var difficulty = (Difficulty)DifficultyBox.SelectedIndex;

        if (difficulty == Difficulty.Endless && mode == GameMode.Standard)
        {
            mode = GameMode.Casual;                 // Endless is Casual-only
            ModeBox.SelectedIndex = (int)mode;
        }

        Vm.NewGame(mode, difficulty);
        UpdateMessage();
        Board.Focus(FocusState.Programmatic);
    }

    private void UpdateMessage() => MessageText.Text = Vm.Status switch
    {
        GameStatus.Won => "You won!",
        GameStatus.Lost => Vm.CanUndo ? "Boom. Ctrl+Z to undo" : "Game over. Ctrl+N for a new game",
        _ => "",
    };

    private void OnNewGame(object sender, RoutedEventArgs e) => StartNew();
    private void OnUndo(object sender, RoutedEventArgs e) { Vm.Undo(); Board.Focus(FocusState.Programmatic); }

    private void OnNewAccelerator(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { StartNew(); a.Handled = true; }
    private void OnUndoAccelerator(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { Vm.Undo(); a.Handled = true; }
    private void OnFlagModeAccelerator(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { Vm.ToggleFlagMode(); a.Handled = true; }
}