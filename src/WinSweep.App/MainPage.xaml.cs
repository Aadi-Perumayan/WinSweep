using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using WinSweep.Core;
using WinSweep.ViewModels;

namespace WinSweep.App;

public sealed partial class MainPage : Page
{
    public GameViewModel Vm { get; } = new();

    private readonly StateStore _store = new();
    private readonly SaveData _data;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private int _ticks;
    private bool _loading = true;   // blocks saves and theme events while we set things up

    public MainPage()
    {
        InitializeComponent();

        _data = _store.Load();
        if (_data.BestTimes is not null)
            foreach (var kv in _data.BestTimes) Vm.BestTimes[kv.Key] = kv.Value;

        RestoreOrStart();

        Board.Attach(Vm);
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Vm.Status) or nameof(Vm.WinMessage)) UpdateMessage();
        };
        Vm.Changed += _ => SaveNow();

        _timer.Tick += (_, _) =>
        {
            Vm.Tick();
            // Every ~5 seconds while playing, so the saved timer stays fairly fresh.
            if (++_ticks % 25 == 0 && Vm.Status == GameStatus.Playing) SaveNow();
        };
        _timer.Start();

        Loaded += (_, _) =>
        {
            ApplyTheme();   // needs XamlRoot, which only exists once the page is loaded
            Board.Focus(FocusState.Programmatic);
        };

        UpdateMessage();
        _loading = false;
    }

    // ---- Startup ----

    private void RestoreOrStart()
    {
        var mode = Enum.IsDefined(_data.Mode) ? _data.Mode : GameMode.Standard;
        var difficulty = Enum.IsDefined(_data.Difficulty) ? _data.Difficulty : Difficulty.Beginner;
        if (difficulty == Difficulty.Endless && mode == GameMode.Standard) mode = GameMode.Casual;

        // Radio order matches the enum order.
        ModeRadios.SelectedIndex = (int)mode;
        DifficultyRadios.SelectedIndex = (int)difficulty;
        ThemeRadios.SelectedIndex = _data.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 };

        if (_data.Game is not null)
        {
            double seconds = double.IsFinite(_data.ElapsedSeconds)
                ? Math.Clamp(_data.ElapsedSeconds, 0, 359_999)
                : 0;
            if (Vm.Resume(mode, difficulty, _data.Game, TimeSpan.FromSeconds(seconds))) return;
        }

        Vm.NewGame(mode, difficulty);
    }

    // ---- Saving ----

    private void SaveNow()
    {
        if (_loading) return;

        Vm.Tick();
        var snapshot = Vm.CaptureGame();

        _data.Mode = Vm.Mode;
        _data.Difficulty = Vm.Difficulty;
        _data.Game = snapshot;
        _data.ElapsedSeconds = snapshot is null ? 0 : Vm.Elapsed.TotalSeconds;
        _data.BestTimes = new Dictionary<string, double>(Vm.BestTimes);
        _data.Theme = ThemeRadios.SelectedIndex switch { 1 => "Light", 2 => "Dark", _ => "System" };

        _store.Save(_data);
    }

    // ---- UI actions ----

    private void StartNew()
    {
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
            GameStatus.Won  => Vm.WinMessage.Length > 0 ? Vm.WinMessage : "You won!",
            GameStatus.Lost => Vm.CanUndo ? "Boom. Ctrl+Z to undo" : "Game over. Ctrl+N for a new game",
            _ => "",
        };
        MessageText.Text = text;
        MessageText.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyTheme()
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

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ApplyTheme();
        SaveNow();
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