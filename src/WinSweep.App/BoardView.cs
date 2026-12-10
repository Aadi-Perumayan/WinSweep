using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;
using WinSweep.Core;
using WinSweep.ViewModels;
using static WinSweep.App.Fx;

namespace WinSweep.App;

/// <summary>
/// Draws the board on one Win2D canvas and turns mouse/keyboard input into ViewModel calls.
/// What things look like is delegated to an <see cref="ISkin"/>.
/// </summary>
public sealed class BoardView : UserControl
{
    private const float MinCell = 12f, MaxCell = 96f, DragThreshold = 5f;

    // ---- Animation timings (milliseconds) ----
    private const double RevealMs = 180, FlagMs = 160;
    private const double CascadePerCellMs = 24, CascadeMaxDelayMs = 450;
    private const double WinBaseMs = 220, WinPerCellMs = 22, WinMaxDelayMs = 700, WinDurMs = 280;
    private const double LossBaseMs = 300, LossPerCellMs = 18, LossMaxDelayMs = 500, LossDurMs = 220, PulseMs = 500;

    // ---- Pan inertia (speeds are screen pixels per millisecond) ----
    private const float InertiaTauMs = 260f;        // bigger = glides further
    private const float InertiaStartSpeed = 0.15f;  // slower releases just stop
    private const float InertiaStopSpeed = 0.02f;
    private const float InertiaMaxSpeed = 6f;
    private const double InertiaFlickWindowMs = 70; // must still be moving this recently when released

    private readonly CanvasControl _canvas = new();
    private readonly Grid _root = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private GameViewModel? _vm;
    private IBoard? _lastBoard;
    private bool _needsFit;
    private ISkin _skin = new Win11Skin();

    // Camera
    private Vector2 _origin;   // board cell shown at the top-left corner
    private float _cs = 32f;   // pixels (DIPs) per cell

    // Input state
    private enum Gesture { None, Left, Right, Middle, SpacePan }
    private Gesture _gesture;
    private Vector2 _downPos, _lastPos;
    private bool _moved, _spaceHeld, _spaceUsed;
    private Coord? _hover;

    // Keyboard cursor (arrow-key play)
    private Coord? _kbd;
    private bool _kbdActive;   // true after an arrow key, false again once the mouse moves or clicks

    // Pan inertia state
    private Vector2 _vel, _velPos;
    private double _lastMoveT, _lastFrameT;
    private bool _inertia;

    // Animation state. Only cells that are animating have entries, so cost scales with
    // what is moving, not with board size.
    private enum EndKind { None, Win, Loss }
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double Now => Clock.Elapsed.TotalMilliseconds;
    private readonly UISettings _ui = new();
    private readonly Dictionary<Coord, double> _reveals = new(); // cell -> start time (may be in the future)
    private readonly Dictionary<Coord, double> _flags = new();
    private IBoard? _animBoard;
    private GameStatus _prevStatus;
    private EndKind _endKind;
    private double _endStart, _endEnd;
    private Coord _endOrigin;
    private Coord? _pending;   // the cell the user just clicked, so a flag change can be attributed to it
    private bool _looping;

    public BoardView()
    {
        _root.Children.Add(_canvas);
        Content = _root;
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Disabled; // arrows belong to the board

        _canvas.Draw += OnDraw;
        _root.PointerPressed += OnPressed;
        _root.PointerMoved += OnMoved;
        _root.PointerReleased += OnReleased;
        _root.PointerCanceled += (_, _) => CancelGesture();
        _root.PointerCaptureLost += (_, _) => CancelGesture();
        _root.PointerExited += (_, _) => { _hover = null; _canvas.Invalidate(); };
        _root.PointerWheelChanged += OnWheel;

        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;
        GotFocus += (_, _) => _canvas.Invalidate();
        LostFocus += (_, _) => { _spaceHeld = false; _canvas.Invalidate(); };
        ActualThemeChanged += (_, _) => _canvas.Invalidate();   // repaint with the new palette
        Unloaded += (_, _) => StopLoop();
    }

    /// <summary>The current look. Changing it redraws immediately.</summary>
    public ISkin Skin
    {
        get => _skin;
        set
        {
            _skin = value ?? new Win11Skin();
            _canvas.Invalidate();
        }
    }

    public void Attach(GameViewModel vm)
    {
        _vm = vm;
        _needsFit = true;
        _animBoard = vm.Board;
        _prevStatus = vm.Board.Status;
        vm.Changed += OnVmChanged;
        _canvas.Invalidate();
    }
    /// <summary>Centre of a cell in this control's own coordinates (DIPs). Used to start the loss ripple at the mine you hit.</summary>
    public Windows.Foundation.Point CellCenter(Coord c) =>
        new((c.X + 0.5 - _origin.X) * _cs, (c.Y + 0.5 - _origin.Y) * _cs);
    private void CancelGesture()
    {
        _gesture = Gesture.None;
        _canvas.Invalidate();   // clears any press preview
    }

    // ---------------- Animation control ----------------

    /// <summary>Returns true if the board object changed (new game or resume), in which case all animation state is reset.</summary>
    private bool SyncBoard(IBoard board)
    {
        if (ReferenceEquals(board, _animBoard)) return false;
        _animBoard = board;
        _prevStatus = board.Status;
        _reveals.Clear();
        _flags.Clear();
        _endKind = EndKind.None;
        _endEnd = double.NegativeInfinity;
        _inertia = false;
        _vel = default;
        _kbd = null;
        _kbdActive = false;
        return true;
    }

    private void OnVmChanged(MoveResult r)
    {
        var vm = _vm;
        if (vm is null) return;
        var board = vm.Board;

        if (SyncBoard(board)) { _canvas.Invalidate(); return; }

        double now = Now;
        bool animate = _ui.AnimationsEnabled;
        var status = board.Status;

        // Won / Lost sequences, and cancelling them when Casual undo reverts a loss.
        if (status != _prevStatus)
        {
            if (status is GameStatus.Won or GameStatus.Lost) StartEnd(board, r, status, now, animate);
            else { _endKind = EndKind.None; _endEnd = double.NegativeInfinity; }
        }
        _prevStatus = status;

        if (animate && r.Revealed.Count > 0)
            StartCascade(r.Revealed, board, now);
        else if (animate && r.Changed && _pending is { } pc && board.GetState(pc) == CellState.Flagged)
            _flags[pc] = now;

        if (IsAnimating(now)) EnsureLoop();
        _canvas.Invalidate();
    }

    private void StartCascade(IReadOnlyList<Coord> revealed, IBoard board, double now)
    {
        var origin = revealed[0];   // flood fill reports cells in reveal order, starting at the click
        double maxDist = 0;
        foreach (var c in revealed) maxDist = Math.Max(maxDist, Dist(c, origin));
        double per = maxDist > 0 ? Math.Min(CascadePerCellMs, CascadeMaxDelayMs / maxDist) : 0;
        foreach (var c in revealed)
            if (board.GetState(c) == CellState.Revealed)   // ignores cells an undo just hid again
                _reveals[c] = now + Dist(c, origin) * per;
    }

    private void StartEnd(IBoard board, MoveResult r, GameStatus status, double now, bool animate)
    {
        _endKind = status == GameStatus.Won ? EndKind.Win : EndKind.Loss;
        if (_endKind == EndKind.Loss && board.HitMine is { } hm) _endOrigin = hm;
        else if (r.Revealed.Count > 0) _endOrigin = r.Revealed[0];
        else _endOrigin = default;

        if (!animate)
        {
            _endStart = -1e9;       // already finished
            _endEnd = double.NegativeInfinity;
            return;
        }
        _endStart = now;
        _endEnd = _endKind == EndKind.Win
            ? now + WinBaseMs + WinMaxDelayMs + WinDurMs
            : now + Math.Max(PulseMs, LossBaseMs + LossMaxDelayMs + LossDurMs);
    }

    private bool IsAnimating(double now) => _reveals.Count > 0 || _flags.Count > 0 || now < _endEnd || _inertia;

    private void EnsureLoop()
    {
        if (_looping) return;
        _looping = true;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopLoop()
    {
        if (!_looping) return;
        CompositionTarget.Rendering -= OnFrame;
        _looping = false;
    }

    /// <summary>Runs once per display frame, but only while something is animating.</summary>
    private void OnFrame(object? sender, object e)
    {
        double now = Now;
        foreach (var (k, st) in _reveals) if (now >= st + RevealMs) _reveals.Remove(k);
        foreach (var (k, st) in _flags) if (now >= st + FlagMs) _flags.Remove(k);
        if (_inertia) StepInertia(now);
        _canvas.Invalidate();                 // the last invalidate draws the settled final frame
        if (!IsAnimating(now)) StopLoop();
    }

    // ---------------- Pan inertia ----------------

    private void StartInertia()
    {
        if (!_ui.AnimationsEnabled) return;
        if (Now - _lastMoveT > InertiaFlickWindowMs) return;   // the pointer had already stopped
        float speed = _vel.Length();
        if (speed < InertiaStartSpeed) return;
        if (speed > InertiaMaxSpeed) _vel *= InertiaMaxSpeed / speed;
        _inertia = true;
        _lastFrameT = Now;
        EnsureLoop();
    }

    private void StopInertia()
    {
        _inertia = false;
        _vel = default;
    }

    private void StepInertia(double now)
    {
        float dt = (float)Math.Clamp(now - _lastFrameT, 0.0, 50.0);
        _lastFrameT = now;

        _origin -= _vel * dt / _cs;
        var expected = _origin;
        ClampOrigin();
        if (_origin.X != expected.X) _vel.X = 0f;   // hit an edge: stop sliding that way
        if (_origin.Y != expected.Y) _vel.Y = 0f;

        _vel *= MathF.Exp(-dt / InertiaTauMs);       // damping
        _hover = CellAt(_lastPos);                   // the pointer is still, but the board moves under it

        if (_vel.Length() < InertiaStopSpeed) StopInertia();
    }

    // ---------------- Animation maths ----------------

    private static double Dist(Coord a, Coord b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Scale 0.82 -> 1.06 -> 1.0 plus a quick fade-in. t is 0..1.</summary>
    private static void Spring(float t, out float scale, out float alpha)
    {
        t = Math.Clamp(t, 0f, 1f);
        alpha = Math.Clamp(t * 3f, 0f, 1f);
        scale = t < 0.55f
            ? 0.82f + 0.24f * Ease(t / 0.55f)
            : 1.06f - 0.06f * Ease((t - 0.55f) / 0.45f);
    }

    /// <summary>Progress 0..1 of the win/loss wave at a cell, based on its distance from the wave origin.</summary>
    private float EndT(Coord c, double now, double baseMs, double perCellMs, double maxDelayMs, double durMs)
    {
        if (_endKind == EndKind.None) return 1f;   // game was already over when first drawn
        double delay = baseMs + Math.Min(Dist(c, _endOrigin) * perCellMs, maxDelayMs);
        return (float)Math.Clamp((now - _endStart - delay) / durMs, 0.0, 1.0);
    }

    // ---------------- Camera helpers ----------------

    private static Vector2 ToVec(Windows.Foundation.Point p) => new((float)p.X, (float)p.Y);

    private Coord CellAt(Vector2 p) => new(
        (int)MathF.Floor(_origin.X + p.X / _cs),
        (int)MathF.Floor(_origin.Y + p.Y / _cs));

    private void Fit(IBoard board, float w, float h)
    {
        if (board is FixedBoard fb)
        {
            float fit = MathF.Min((w - 40f) / fb.Width, (h - 40f) / fb.Height);
            _cs = Math.Clamp(fit, MinCell, 40f);
            _origin = new Vector2(fb.Width / 2f - w / (2f * _cs), fb.Height / 2f - h / (2f * _cs));
        }
        else
        {
            _cs = 32f;
            _origin = new Vector2(-w / (2f * _cs), -h / (2f * _cs));
        }
    }

    /// <summary>On fixed boards, never let the board be dragged completely out of view.</summary>
    private void ClampOrigin()
    {
        if (_vm?.Board is not FixedBoard fb) return;
        float vw = (float)_canvas.ActualWidth / _cs, vh = (float)_canvas.ActualHeight / _cs;
        _origin.X = Math.Clamp(_origin.X, 1f - vw, fb.Width - 1f);
        _origin.Y = Math.Clamp(_origin.Y, 1f - vh, fb.Height - 1f);
    }

    /// <summary>Zooms by a factor, keeping the board point under screen position p fixed.</summary>
    private void ZoomBy(float factor, Vector2 p)
    {
        float newCs = Math.Clamp(_cs * factor, MinCell, MaxCell);
        Vector2 worldUnderPoint = _origin + p / _cs;
        _cs = newCs;
        _origin = worldUnderPoint - p / _cs;
        ClampOrigin();
        _canvas.Invalidate();
    }

    // ---------------- Keyboard cursor helpers ----------------

    private Coord ClampToBoard(Coord c)
    {
        if (_vm?.Board is FixedBoard fb)
            return new Coord(Math.Clamp(c.X, 0, fb.Width - 1), Math.Clamp(c.Y, 0, fb.Height - 1));
        return c;
    }

    private bool IsInView(Coord c, float w, float h) =>
        c.X + 1 > _origin.X && c.X < _origin.X + w / _cs &&
        c.Y + 1 > _origin.Y && c.Y < _origin.Y + h / _cs;

    /// <summary>
    /// Makes sure the keyboard cursor exists and is on screen.
    /// Returns true if a usable cursor was already there; otherwise it places one
    /// (under the mouse if the mouse is over the board, else at the middle of the view) and returns false.
    /// </summary>
    private bool EnsureCursor()
    {
        float w = (float)_canvas.ActualWidth, h = (float)_canvas.ActualHeight;
        if (_kbd is { } k && IsInView(k, w, h)) return true;

        Coord start = _hover is { } hv && ClampToBoard(hv) == hv && IsInView(hv, w, h)
            ? hv
            : CellAt(new Vector2(w / 2f, h / 2f));
        _kbd = ClampToBoard(start);
        return false;
    }

    private void MoveCursor(int dx, int dy)
    {
        if (_kbd is not { } k) return;
        k = ClampToBoard(new Coord(k.X + dx, k.Y + dy));
        _kbd = k;

        // Scroll just enough to keep the cursor on screen (with a margin on the infinite board).
        float vw = (float)_canvas.ActualWidth / _cs, vh = (float)_canvas.ActualHeight / _cs;
        bool endless = _vm?.Board is not FixedBoard;
        float mx = endless ? Math.Min(2f, vw / 2f - 1f) : 0f;
        float my = endless ? Math.Min(2f, vh / 2f - 1f) : 0f;
        if (mx < 0f) mx = 0f;
        if (my < 0f) my = 0f;

        if (k.X < _origin.X + mx) _origin.X = k.X - mx;
        else if (k.X + 1 > _origin.X + vw - mx) _origin.X = k.X + 1 - vw + mx;
        if (k.Y < _origin.Y + my) _origin.Y = k.Y - my;
        else if (k.Y + 1 > _origin.Y + vh - my) _origin.Y = k.Y + 1 - vh + my;
        ClampOrigin();
    }

    // ---------------- Drawing ----------------

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_vm is null) return;
        float w = (float)sender.ActualWidth, h = (float)sender.ActualHeight;
        if (w < 1f || h < 1f) return;

        var pal = ActualTheme == ElementTheme.Dark ? Palette.Dark : Palette.Light;
        var board = _vm.Board;
        SyncBoard(board);
        if (!ReferenceEquals(board, _lastBoard)) { _lastBoard = board; _needsFit = true; }
        if (_needsFit) { Fit(board, w, h); _needsFit = false; }

        double now = Now;
        var ds = args.DrawingSession;
        var fixedBoard = board as FixedBoard;
        var skin = _skin;

        // Panel behind a fixed-size board.
        if (fixedBoard is not null)
            skin.DrawBoardCard(ds, pal, -_origin.X * _cs, -_origin.Y * _cs,
                fixedBoard.Width * _cs, fixedBoard.Height * _cs, _cs);

        // Visible cell range (inclusive).
        int x0 = (int)MathF.Floor(_origin.X), y0 = (int)MathF.Floor(_origin.Y);
        int x1 = (int)MathF.Floor(_origin.X + w / _cs), y1 = (int)MathF.Floor(_origin.Y + h / _cs);
        if (fixedBoard is not null)
        {
            x0 = Math.Max(x0, 0); y0 = Math.Max(y0, 0);
            x1 = Math.Min(x1, fixedBoard.Width - 1); y1 = Math.Min(y1, fixedBoard.Height - 1);
        }
        if (x0 > x1 || y0 > y1) return;

        var status = board.Status;
        bool over = status is GameStatus.Lost or GameStatus.Won;
        Coord? hit = board.HitMine;
        float pulse = _endKind == EndKind.Loss
            ? (float)Math.Clamp((now - _endStart) / PulseMs, 0.0, 1.0)
            : 1f;

        // The cell that gets the "hover lift": the keyboard cursor while using the keyboard, else the mouse cell.
        Coord? liftCell = _kbdActive ? _kbd : _hover;

        // Press preview: while left/middle is held (and not dragged), show what the click will touch.
        //  - on a revealed number: its hidden neighbours look pressed (the chord preview)
        //  - on a hidden cell: that cell looks pressed (not in flag mode, where a click flags)
        bool hasPress = false, chordPress = false;
        int pressX = 0, pressY = 0;
        if (!over && !_moved && (_gesture == Gesture.Left || _gesture == Gesture.Middle) && _hover is { } hv
            && (fixedBoard is null || (hv.X >= 0 && hv.Y >= 0 && hv.X < fixedBoard.Width && hv.Y < fixedBoard.Height)))
        {
            var hs = board.GetState(hv);
            if (hs == CellState.Revealed && board.AdjacentMines(hv) > 0)
            { hasPress = true; chordPress = true; pressX = hv.X; pressY = hv.Y; }
            else if (hs == CellState.Hidden && _gesture == Gesture.Left && !_vm.IsFlagMode)
            { hasPress = true; pressX = hv.X; pressY = hv.Y; }
        }

        bool IsFlag(int nx, int ny)
        {
            if (fixedBoard is not null && (nx < 0 || ny < 0 || nx >= fixedBoard.Width || ny >= fixedBoard.Height))
                return false;
            return board.GetState(new Coord(nx, ny)) == CellState.Flagged;
        }

        skin.BeginFrame(_cs);
        try
        {
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    var c = new Coord(x, y);
                    var g = new CellGeom((x - _origin.X) * _cs, (y - _origin.Y) * _cs, _cs);

                    switch (board.GetState(c))
                    {
                        case CellState.Revealed:
                        {
                            if (hit == c)
                            {
                                skin.DrawHitMine(ds, pal, g, pulse);
                                break;
                            }
                            float e = 1f;
                            if (_reveals.TryGetValue(c, out double rs))
                                e = Ease((float)((now - rs) / RevealMs));
                            skin.DrawRevealed(ds, pal, g, e);
                            int n = board.AdjacentMines(c);
                            if (n > 0 && e > 0f) skin.DrawNumber(ds, pal, g, n, e);
                            break;
                        }
                        case CellState.Flagged:
                        {
                            var joins = Joins.None;
                            if (IsFlag(x - 1, y)) joins |= Joins.Left;
                            if (IsFlag(x + 1, y)) joins |= Joins.Right;
                            if (IsFlag(x, y - 1)) joins |= Joins.Up;
                            if (IsFlag(x, y + 1)) joins |= Joins.Down;
                            skin.DrawHidden(ds, pal, g, pal.Hidden, joins);

                            bool wrong = status == GameStatus.Lost && !board.IsMine(c);
                            var flagColor = wrong ? pal.Critical : pal.Accent;
                            float fs = 1f, fa = 1f;
                            if (_flags.TryGetValue(c, out double fst))
                                Spring((float)((now - fst) / FlagMs), out fs, out fa);
                            skin.DrawFlag(ds, pal, g, flagColor, fs, fa);
                            break;
                        }
                        default: // Hidden
                        {
                            bool hot = !over && liftCell == c;
                            bool isMine = over && board.IsMine(c);   // IsMine is only meaningful once mines exist
                            var fill = hot ? pal.Hover : pal.Hidden;

                            bool pressed = hasPress &&
                                (chordPress ? (Math.Abs(x - pressX) <= 1 && Math.Abs(y - pressY) <= 1)
                                            : (x == pressX && y == pressY));
                            if (pressed) fill = Mix(pal.Hidden, pal.Revealed, 0.6f);

                            float wp = 0f;
                            if (status == GameStatus.Won && isMine)
                            {
                                wp = EndT(c, now, WinBaseMs, WinPerCellMs, WinMaxDelayMs, WinDurMs);
                                if (wp > 0f)
                                    fill = Mix(pal.Hidden, pal.Accent, 0.12f * wp + 0.30f * MathF.Sin(MathF.PI * wp));
                            }

                            skin.DrawHidden(ds, pal, g, fill, Joins.None);

                            if (status == GameStatus.Lost && isMine)
                            {
                                float p = EndT(c, now, LossBaseMs, LossPerCellMs, LossMaxDelayMs, LossDurMs);
                                if (p > 0f)
                                {
                                    float k = Ease(p);
                                    skin.DrawMine(ds, pal, g, k, 0.6f + 0.4f * k);
                                }
                            }
                            else if (wp > 0f)
                            {
                                Spring(wp, out float ws, out float wa);
                                skin.DrawFlag(ds, pal, g, pal.Accent, ws, wa);
                            }
                            break;
                        }
                    }
                }
            }
        }
        finally
        {
            skin.EndFrame();
        }

        // Keyboard cursor: an accent outline, shown only while arrow keys are in use and the board has focus.
        if (_kbdActive && _kbd is { } kc && FocusState != FocusState.Unfocused && IsInView(kc, w, h))
        {
            float kx = (kc.X - _origin.X) * _cs, ky = (kc.Y - _origin.Y) * _cs;
            float inset = MathF.Max(1f, _cs * 0.04f);
            ds.DrawRoundedRectangle(kx + inset, ky + inset, _cs - 2f * inset, _cs - 2f * inset,
                4f, 4f, pal.Accent, 2f);
        }

        // Expanding ring around the mine that was hit. Drawn last so neighbours don't cover it.
        if (status == GameStatus.Lost && _endKind == EndKind.Loss && pulse < 1f && hit is { } hm)
        {
            float cx = (hm.X + 0.5f - _origin.X) * _cs, cy = (hm.Y + 0.5f - _origin.Y) * _cs;
            float rr = _cs * (0.35f + 0.65f * Ease(pulse));
            ds.DrawCircle(cx, cy, rr, Alpha(pal.Critical, 0.55f * (1f - pulse)), 2f);
        }
    }

    // ---------------- Pointer input ----------------

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        StopInertia();   // grabbing the board stops a glide
        _kbdActive = false;
        if (_gesture != Gesture.None) return;

        var pt = e.GetCurrentPoint(_root);
        Focus(FocusState.Pointer);

        _gesture = pt.Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed   => _spaceHeld ? Gesture.SpacePan : Gesture.Left,
            PointerUpdateKind.RightButtonPressed  => Gesture.Right,
            PointerUpdateKind.MiddleButtonPressed => Gesture.Middle,
            _ => Gesture.None,
        };
        if (_gesture == Gesture.None) return;
        if (_gesture == Gesture.SpacePan) _spaceUsed = true; // so releasing Space won't also flag

        _downPos = _lastPos = _velPos = ToVec(pt.Position);
        _lastMoveT = Now;
        _vel = default;
        _moved = false;
        _hover = CellAt(_downPos);
        _root.CapturePointer(e.Pointer);
        _canvas.Invalidate();   // show the press preview
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = ToVec(e.GetCurrentPoint(_root).Position);
        if (p != _lastPos) _kbdActive = false;   // the mouse takes over from the keyboard

        var cell = CellAt(p);
        if (_hover != cell) { _hover = cell; _canvas.Invalidate(); }

        if (_gesture == Gesture.None) { _lastPos = p; return; }

        if (!_moved && Vector2.Distance(p, _downPos) > DragThreshold)
        {
            _moved = true;
            _canvas.Invalidate();   // a drag cancels the press preview
        }

        if (_moved && _gesture is Gesture.Right or Gesture.SpacePan)
        {
            _origin -= (p - _lastPos) / _cs;
            ClampOrigin();
            _canvas.Invalidate();

            // Track a smoothed release velocity for inertia.
            double t = Now;
            float dtm = (float)(t - _lastMoveT);
            if (dtm >= 4f)
            {
                _vel = Vector2.Lerp(_vel, (p - _velPos) / dtm, 0.35f);
                _velPos = p;
                _lastMoveT = t;
            }
        }
        _lastPos = p;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_gesture == Gesture.None) return;
        var g = _gesture;
        bool moved = _moved;
        var cell = CellAt(ToVec(e.GetCurrentPoint(_root).Position));
        _gesture = Gesture.None;
        _root.ReleasePointerCapture(e.Pointer);

        if (moved && g is Gesture.Right or Gesture.SpacePan) StartInertia();
        _canvas.Invalidate();   // clears the press preview
        if (moved || _vm is null) return; // a drag never clicks

        _pending = cell;
        try
        {
            switch (g)
            {
                case Gesture.Left:   _vm.Primary(cell); break;
                case Gesture.Right:  _vm.Flag(cell);    break;
                case Gesture.Middle: _vm.Chord(cell);   break;
            }
        }
        finally { _pending = null; }
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        StopInertia();
        var pt = e.GetCurrentPoint(_root);
        ZoomBy(MathF.Pow(1.1f, pt.Properties.MouseWheelDelta / 120f), ToVec(pt.Position));
        e.Handled = true;
    }

    // ---------------- Keyboard ----------------

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>The cell a keyboard action applies to: the keyboard cursor, or the mouse cell if the mouse was used last.</summary>
    private Coord? KeyTarget => _kbdActive ? _kbd : _hover;

    private void ActAt(Coord c, Action<Coord> action)
    {
        _pending = c;
        try { action(c); }
        finally { _pending = null; }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_vm is null) return;

        // Leave Ctrl/Alt shortcuts (Ctrl+N, Ctrl+Z ...) to the page.
        if (IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu)) return;

        float w = (float)_canvas.ActualWidth, h = (float)_canvas.ActualHeight;

        switch (e.Key)
        {
            case VirtualKey.Left:
            case VirtualKey.Right:
            case VirtualKey.Up:
            case VirtualKey.Down:
            {
                StopInertia();
                int dx = e.Key == VirtualKey.Left ? -1 : e.Key == VirtualKey.Right ? 1 : 0;
                int dy = e.Key == VirtualKey.Up ? -1 : e.Key == VirtualKey.Down ? 1 : 0;
                // The first press only shows the cursor; later presses move it.
                if (EnsureCursor()) MoveCursor(dx, dy);
                _kbdActive = true;
                _canvas.Invalidate();
                e.Handled = true;
                break;
            }

            case VirtualKey.Enter:
            {
                bool had = EnsureCursor();
                _kbdActive = true;
                if (had && _kbd is { } c) ActAt(c, _vm.Primary);
                _canvas.Invalidate();
                e.Handled = true;
                break;
            }

            case VirtualKey.Space:
                if (!_spaceHeld) { _spaceHeld = true; _spaceUsed = false; }
                e.Handled = true;
                break;

            case VirtualKey.F:
                _vm.ToggleFlagMode();
                e.Handled = true;
                break;

            case VirtualKey.Add:
            case (VirtualKey)187:   // '=' / '+' on the main keyboard
                ZoomBy(1.15f, new Vector2(w / 2f, h / 2f));
                e.Handled = true;
                break;

            case VirtualKey.Subtract:
            case (VirtualKey)189:   // '-' on the main keyboard
                ZoomBy(1f / 1.15f, new Vector2(w / 2f, h / 2f));
                e.Handled = true;
                break;

            case VirtualKey.Home:
                StopInertia();
                Fit(_vm.Board, w, h);
                _canvas.Invalidate();
                e.Handled = true;
                break;
        }
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Space) return;

        // A tap of Space (no Space+drag in between) = smart action (chord or flag) at the target cell.
        if (_spaceHeld && !_spaceUsed && _vm is not null && KeyTarget is { } c)
            ActAt(c, _vm.Smart);

        _spaceHeld = false;
        e.Handled = true;
    }
}