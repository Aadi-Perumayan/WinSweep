using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;
using Windows.UI.ViewManagement;
using WinSweep.Core;
using WinSweep.ViewModels;

namespace WinSweep.App;

public sealed partial class MainPage : Page
{
    public GameViewModel Vm { get; } = new();

    private readonly StateStore _store = new();
    private readonly SaveData _data;
    private readonly ScoreBook _scores;
    private readonly UISettings _ui = new();

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _endTimer = new();   // waits for the board animation, then shows the popup
    private int _ticks;
    private bool _loading = true;   // blocks saves and theme events while we set things up

    private GameStatus _prevStatus;
    private ScoreEntry? _lastEntry;   // the record just set by the current win, if any
    private int _lastRank;
    private bool _skipRefocus;        // set when the end popup closes only to open another flyout

    private readonly List<Storyboard> _fx = new();   // running win/loss effects

    private const double RingSize = 100;

    public MainPage()
    {
        InitializeComponent();

        _data = _store.Load();
        _data.Scores ??= new();
        _data.PlayerName = CleanName(_data.PlayerName);
        _scores = new ScoreBook(_data.Scores);

        if (_data.BestTimes is not null)
            foreach (var kv in _data.BestTimes) Vm.BestTimes[kv.Key] = kv.Value;

        RestoreOrStart();
        _prevStatus = Vm.Status;
        Board.Attach(Vm);
        ApplyLook();

        NameBox.Text = _data.PlayerName;
        WireUpPopups();

        // Keep the effects layer from painting over the title bar.
        FxLayer.SizeChanged += (_, e) =>
            FxLayer.Clip = new RectangleGeometry
            {
                Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height)
            };

        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Vm.Status) or nameof(Vm.WinMessage)) UpdateMessage();
            if (e.PropertyName == nameof(Vm.Status)) OnStatusChanged();
        };
        Vm.Changed += _ => SaveNow();

        _timer.Tick += (_, _) =>
        {
            Vm.Tick();
            // Every ~5 seconds while playing, so the saved timer stays fairly fresh.
            if (++_ticks % 25 == 0 && Vm.Status == GameStatus.Playing) SaveNow();
        };
        _timer.Start();

        _endTimer.Tick += OnEndTimer;

        Loaded += (_, _) =>
        {
            ApplyTheme();   // needs XamlRoot, which only exists once the page is loaded
            Board.Focus(FocusState.Programmatic);
        };

        UpdateMessage();
        _loading = false;
    }

    /// <summary>Hooks up the popups and flyouts. Done in code so the XAML stays simple.</summary>
    private void WireUpPopups()
    {
        // End-of-game popup (attached to the pill).
        if (FlyoutBase.GetAttachedFlyout(Pill) is { } endFlyout)
        {
            endFlyout.Opened += (_, _) =>
            {
                if (NamePanel.Visibility == Visibility.Visible)
                {
                    NameBox.Focus(FocusState.Programmatic);
                    NameBox.SelectAll();
                }
            };
            endFlyout.Closed += (_, _) =>
            {
                if (_skipRefocus) { _skipRefocus = false; return; }
                Board.Focus(FocusState.Programmatic);
            };
        }

        SaveNameButton.Click += (_, _) => { CommitName(); HideEnd(); };
        NameBox.KeyDown += OnNameKeyDown;
        EndNewGameButton.Click += (_, _) => { HideEnd(); StartNew(); };
        EndUndoButton.Click += (_, _) => { HideEnd(); DoUndo(); };
        EndScoresButton.Click += (_, _) =>
        {
            _skipRefocus = true;
            HideEnd();
            // Open the scores a moment later, once the popup has finished closing.
            DispatcherQueue.TryEnqueue(() => ScoresButton.Flyout?.ShowAt(ScoresButton));
        };

        // Best-times flyout.
        ScoreDiffBox.SelectionChanged += (_, _) => RefreshScores();
        if (ScoresButton.Flyout is { } sf)
        {
            sf.Opening += (_, _) => PrepareScores();
            sf.Closed += (_, _) => Board.Focus(FocusState.Programmatic);
        }

        // Settings flyout: hand the keyboard back to the board when it closes.
        if (SettingsButton.Flyout is { } gf)
            gf.Closed += (_, _) => Board.Focus(FocusState.Programmatic);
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
        LookRadios.SelectedIndex = Skins.IndexOf(_data.Look);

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
        _data.Look = Skins.KeyAt(LookRadios.SelectedIndex);
        // _data.Scores is the same dictionary the ScoreBook edits, and _data.PlayerName is set by CommitName.
        _store.Save(_data);
    }

    // ---- UI actions ----

    private void StartNew()
    {
        StopEffects();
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

    private void DoUndo()
    {
        Vm.Undo();
        UpdateMessage();
        Board.Focus(FocusState.Programmatic);
    }

    private void UpdateMessage()
    {
        string text = Vm.Status switch
        {
            GameStatus.Won => Vm.WinMessage.Length > 0 ? Vm.WinMessage : "You won!",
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

    private void ApplyLook()
    {
        Board.Skin = Skins.Create(Skins.KeyAt(LookRadios.SelectedIndex));
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ApplyTheme();
        SaveNow();
    }

    private void OnLookChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ApplyLook();
        SaveNow();
    }

    private void OnNewGame(object sender, RoutedEventArgs e)
    {
        SettingsButton.Flyout?.Hide();
        StartNew();
    }

    private void OnUndo(object sender, RoutedEventArgs e) => DoUndo();

    private void OnNewAccelerator(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        HideEnd();
        StartNew();
        a.Handled = true;
    }

    private void OnUndoAccelerator(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        DoUndo();
        a.Handled = true;
    }

    // ---- End of game: record the time, play the effect, then show the popup ----

    private void OnStatusChanged()
    {
        var s = Vm.Status;
        if (s == _prevStatus) return;
        _prevStatus = s;

        if (s is GameStatus.Won or GameStatus.Lost)
        {
            OnGameEnded(s);
        }
        else
        {
            HideEnd();        // new game, or Casual undo took back a loss
            StopEffects();
        }
    }

    private void OnGameEnded(GameStatus status)
    {
        _lastEntry = null;
        _lastRank = 0;

        // Standard wins go on the scoreboard straight away. The popup only lets you rename the entry.
        if (status == GameStatus.Won && Vm.Mode == GameMode.Standard && Vm.Difficulty != Difficulty.Endless)
        {
            var (entry, rank) = _scores.Add(Vm.Difficulty, _data.PlayerName, Vm.Elapsed.TotalSeconds, DateTime.Now);
            _lastEntry = entry;
            _lastRank = rank;
            SaveNow();
        }

        bool animate = _ui.AnimationsEnabled;
        if (animate)
        {
            if (status == GameStatus.Won) PlayWinEffect();
            else PlayLossEffect();
        }

        int delayMs = !animate ? 150 : status == GameStatus.Won ? 1100 : 800;
        _endTimer.Stop();
        _endTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _endTimer.Start();
    }

    private void OnEndTimer(object? sender, object e)
    {
        _endTimer.Stop();
        var s = Vm.Status;
        if (s is not (GameStatus.Won or GameStatus.Lost)) return;

        string timeText = ScoreFormat.Time(Vm.Elapsed.TotalSeconds);

        if (s == GameStatus.Won)
        {
            if (_lastEntry is { } entry)
            {
                EndTitle.Text = _lastRank == 1 ? "New record!" : $"Top 15: #{_lastRank}";
                EndDetail.Text = $"{ScoreFormat.Time(entry.Seconds)} on {Vm.Difficulty}. Change the name if you like.";
                NameBox.Text = entry.Name;
                NamePanel.Visibility = Visibility.Visible;
            }
            else
            {
                EndTitle.Text = "You won!";
                bool standard = Vm.Mode == GameMode.Standard && Vm.Difficulty != Difficulty.Endless;
                EndDetail.Text = standard
                    ? $"{timeText}. Not in the top 15 this time."
                    : (Vm.WinMessage.Length > 0 ? Vm.WinMessage : "Nice work.");
                NamePanel.Visibility = Visibility.Collapsed;
            }
            EndUndoButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            EndTitle.Text = "Boom";
            EndDetail.Text = Vm.CanUndo
                ? "You hit a mine. Undo to take it back, or start again."
                : "You hit a mine. Game over.";
            NamePanel.Visibility = Visibility.Collapsed;
            EndUndoButton.Visibility = Vm.CanUndo ? Visibility.Visible : Visibility.Collapsed;
        }

        FlyoutBase.ShowAttachedFlyout(Pill);
    }

    private void HideEnd()
    {
        _endTimer.Stop();
        FlyoutBase.GetAttachedFlyout(Pill)?.Hide();
    }

    // ---- Win / loss effects ----

    /// <summary>
    /// Builds one keyframe animation. Each frame is (time in ms, value). The value goes back to
    /// the property's normal setting when the animation ends (FillBehavior.Stop).
    /// </summary>
    private static void Keys(Storyboard sb, DependencyObject target, string property,
                             double delayMs, EasingMode mode, params (double Ms, double Value)[] frames)
    {
        var anim = new DoubleAnimationUsingKeyFrames
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            FillBehavior = FillBehavior.Stop,
        };
        foreach (var (ms, value) in frames)
        {
            anim.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)),
                Value = value,
                EasingFunction = new CubicEase { EasingMode = mode },
            });
        }
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, property);
        sb.Children.Add(anim);
    }

    private void Play(Storyboard sb, Action? whenDone = null)
    {
        _fx.Add(sb);
        sb.Completed += (_, _) =>
        {
            _fx.Remove(sb);
            whenDone?.Invoke();
        };
        sb.Begin();
    }

    /// <summary>Stops anything still running and puts the pill and the effects layer back to normal.</summary>
    private void StopEffects()
    {
        foreach (var sb in _fx.ToList()) sb.Stop();
        _fx.Clear();
        RippleCanvas.Children.Clear();
    }

    /// <summary>The pill flashes golden yellow, swells, and gives a quick shake.</summary>
    private void PlayWinEffect()
    {
        StopEffects();
        var sb = new Storyboard();

        Keys(sb, PillTransform, "ScaleX", 0, EasingMode.EaseOut, (0, 1), (200, 1.14), (620, 1));
        Keys(sb, PillTransform, "ScaleY", 0, EasingMode.EaseOut, (0, 1), (200, 1.14), (620, 1));
        Keys(sb, PillTransform, "TranslateX", 160, EasingMode.EaseInOut,
             (0, 0), (60, -7), (130, 7), (200, -6), (270, 5), (340, -3), (400, 0));
        Keys(sb, PillGlow, "Opacity", 0, EasingMode.EaseOut,
             (0, 0), (110, 0.8), (260, 0.25), (380, 0.75), (900, 0));

        Play(sb);
    }

    /// <summary>The whole page flashes red and two rings ripple out from the mine you hit.</summary>
    private void PlayLossEffect()
    {
        StopEffects();
        var sb = new Storyboard();

        Keys(sb, LossWash, "Opacity", 0, EasingMode.EaseOut, (0, 0), (90, 0.30), (650, 0));

        var origin = LossOrigin();
        double reach = Math.Max(FxLayer.ActualWidth, FxLayer.ActualHeight) * 1.1;
        double endScale = Math.Max(1.0, reach * 2 / RingSize);

        for (int i = 0; i < 2; i++)
        {
            var scale = new ScaleTransform { ScaleX = 0.2, ScaleY = 0.2 };
            var ring = new Ellipse
            {
                Width = RingSize,
                Height = RingSize,
                Stroke = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xE5, 0x48, 0x4D)),
                StrokeThickness = 2,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
                RenderTransform = scale,
            };
            Canvas.SetLeft(ring, origin.X - RingSize / 2);
            Canvas.SetTop(ring, origin.Y - RingSize / 2);
            RippleCanvas.Children.Add(ring);

            double delay = i * 180;
            Keys(sb, scale, "ScaleX", delay, EasingMode.EaseOut, (0, 0.2), (900, endScale));
            Keys(sb, scale, "ScaleY", delay, EasingMode.EaseOut, (0, 0.2), (900, endScale));
            Keys(sb, ring, "Opacity", delay, EasingMode.EaseOut, (0, 0.85), (900, 0));
        }

        Play(sb, () => RippleCanvas.Children.Clear());
    }

    /// <summary>Where the ripple starts, in FxLayer coordinates: the mine that was hit, or the board centre.</summary>
    private Windows.Foundation.Point LossOrigin()
    {
        var local = Vm.Board.HitMine is { } hm
            ? Board.CellCenter(hm)
            : new Windows.Foundation.Point(Board.ActualWidth / 2, Board.ActualHeight / 2);

        // If the mine is scrolled off screen, start the ripple at the nearest edge.
        local.X = Math.Clamp(local.X, 0, Board.ActualWidth);
        local.Y = Math.Clamp(local.Y, 0, Board.ActualHeight);

        return Board.TransformToVisual(FxLayer).TransformPoint(local);
    }

    // ---- Name box ----

    private static string CleanName(string? raw)
    {
        string name = (raw ?? "").Trim();
        if (name.Length == 0) name = "Player";
        if (name.Length > 16) name = name[..16];
        return name;
    }

    private void CommitName()
    {
        string name = CleanName(NameBox.Text);
        _data.PlayerName = name;
        if (_lastEntry is not null) _lastEntry.Name = name;
        NameBox.Text = name;
        SaveNow();
    }

    private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        CommitName();
        HideEnd();
        e.Handled = true;
    }

    // ---- Best-times flyout ----

    private void PrepareScores()
    {
        // Show the tier you are playing (Beginner if you are in Endless).
        ScoreDiffBox.SelectedIndex = Vm.Difficulty == Difficulty.Endless ? 0 : (int)Vm.Difficulty;
        RefreshScores();
    }

    private void RefreshScores()
    {
        int index = Math.Clamp(ScoreDiffBox.SelectedIndex, 0, 3);   // Beginner..Extreme match the enum order
        var rows = _scores.Rows((Difficulty)index);
        ScoreList.ItemsSource = rows;
        bool empty = rows.Count == 0;
        NoScoresText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ScoreList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }
}