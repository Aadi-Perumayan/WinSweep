using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using WinSweep.Core;
using WinSweep.ViewModels;

namespace WinSweep.App;

public sealed partial class MainPage : Page
{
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
        // Radio order matches the enum order.
        var mode = (GameMode)ModeRadios.SelectedIndex;
        var difficulty = (Difficulty)DifficultyRadios.SelectedIndex;

        if (difficulty == Difficulty.Endless && mode == GameMode.Standard)
        {
            mode = GameMode.Casual;                 // Endless is Casual-only
            ModeRadios.SelectedIndex = (int)mode;
        }

        Vm.NewGame(mode, difficulty);
        UpdateMessage();
        Board.Focus(FocusState.Programmatic);
    }

    private void UpdateMessage()
    {
        string text = Vm.Status switch
        {
            GameStatus.Won  => "You won!",
            GameStatus.Lost => Vm.CanUndo ? "Boom. Ctrl+Z to undo" : "Game over. Ctrl+N for a new game",
            _ => "",
        };
        MessageText.Text = text;
        MessageText.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        // Set the theme on the window's root element so Mica and the title bar follow it too.
        if (XamlRoot?.Content is not FrameworkElement root) return;
        root.RequestedTheme = ThemeRadios.SelectedIndex switch
        {
            1 => ElementTheme.Light,
            2 => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    private void OnNewGame(object sender, RoutedEventArgs e)
    {
        SettingsButton.Flyout?.Hide();
        StartNew();
    }

    private void OnUndo(object sender, RoutedEventArgs e)
    {
        Vm.Undo();
        UpdateMessage();
        Board.Focus(FocusState.Programmatic);
    }

    private void OnNewAccelerator(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { StartNew(); a.Handled = true; }
    private void OnUndoAccelerator(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { Vm.Undo(); UpdateMessage(); a.Handled = true; }
    private void OnFlagModeAccelerator(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { Vm.ToggleFlagMode(); a.Handled = true; }
}