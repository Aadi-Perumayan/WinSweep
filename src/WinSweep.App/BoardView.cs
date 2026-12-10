using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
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

namespace WinSweep.App;

/// <summary>Draws the board on one Win2D canvas and turns mouse/keyboard input into ViewModel calls.</summary>
public sealed class BoardView : UserControl
{
    private const float MinCell = 12f, MaxCell = 96f, DragThreshold = 5f;
    private const string IconFont = "Segoe Fluent Icons";
    private const string FlagGlyph = "\uE7C1";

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

    // Camera
    private Vector2 _origin;   // board cell shown at the top-left corner
    private float _cs = 32f;   // pixels (DIPs) per cell

    // Input state
    private enum Gesture { None, Left, Right, Middle, SpacePan }
    private Gesture _gesture;
    private Vector2 _downPos, _lastPos;
    private bool _moved, _spaceHeld, _spaceUsed;
    private Coord? _hover;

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
        LostFocus += (_, _) => _spaceHeld = false;
        Unloaded += (_, _) => StopLoop();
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

    /// <summary>Decelerating ease-out, close to Fluent's "decelerate" curve. Input is clamped to 0..1.</summary>
    private static float Ease(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float u = 1f - t;
        return 1f - u * u * u;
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

    private static Color Alpha(Color c, float a) =>
        Color.FromArgb((byte)(c.A * Math.Clamp(a, 0f, 1f)), c.R, c.G, c.B);

    private static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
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

        // Card behind a fixed-size board.
        if (fixedBoard is not null)
        {
            float pad = _cs * 0.25f;
            float cx = -_origin.X * _cs - pad, cy = -_origin.Y * _cs - pad;
            float cw = fixedBoard.Width * _cs + 2 * pad, ch = fixedBoard.Height * _cs + 2 * pad;
            ds.FillRoundedRectangle(cx, cy, cw, ch, 8f, 8f, pal.Card);
            ds.DrawRoundedRectangle(cx + 0.5f, cy + 0.5f, cw - 1f, ch - 1f, 8f, 8f, pal.Stroke, 1f);
        }

        // Visible cell range (inclusive).
        int x0 = (int)MathF.Floor(_origin.X), y0 = (int)MathF.Floor(_origin.Y);
        int x1 = (int)MathF.Floor(_origin.X + w / _cs), y1 = (int)MathF.Floor(_origin.Y + h / _cs);
        if (fixedBoard is not null)
        {
            x0 = Math.Max(x0, 0); y0 = Math.Max(y0, 0);
            x1 = Math.Min(x1, fixedBoard.Width - 1); y1 = Math.Min(y1, fixedBoard.Height - 1);
        }
        if (x0 > x1 || y0 > y1) return;

        using var numFmt = new CanvasTextFormat
        {
            FontFamily = "Segoe UI Variable Display",
            FontSize = _cs * 0.55f,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            HorizontalAlignment = CanvasHorizontalAlignment.Center,
            VerticalAlignment = CanvasVerticalAlignment.Center,
        };
        using var iconFmt = new CanvasTextFormat
        {
            FontFamily = IconFont,
            FontSize = _cs * 0.5f,
            HorizontalAlignment = CanvasHorizontalAlignment.Center,
            VerticalAlignment = CanvasVerticalAlignment.Center,
        };

        var status = board.Status;
        bool over = status is GameStatus.Lost or GameStatus.Won;
        Coord? hit = board.HitMine;
        float pulse = _endKind == EndKind.Loss
            ? (float)Math.Clamp((now - _endStart) / PulseMs, 0.0, 1.0)
            : 1f;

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

        float half = MathF.Max(1f, _cs * 0.06f) / 2f;
        float size = _cs - half * 2f;
        float radius = MathF.Min(4f, _cs * 0.15f);

        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                var c = new Coord(x, y);
                float px = (x - _origin.X) * _cs, py = (y - _origin.Y) * _cs;
                float ix = px + half, iy = py + half;
                var cell = new Windows.Foundation.Rect(px, py, _cs, _cs);

                switch (board.GetState(c))
                {
                    case CellState.Revealed:
                    {
                        if (hit == c)
                        {
                            DrawHitMine(ds, pal, px, py, ix, iy, size, radius, pulse);
                            break;
                        }

                        // Reveal animation: the raised tile stays underneath while the
                        // recessed cell grows and fades in on top of it.
                        float e = 1f;
                        if (_reveals.TryGetValue(c, out double rs))
                            e = Ease((float)((now - rs) / RevealMs));

                        if (e < 1f)
                        {
                            DrawRaisedTile(ds, pal, ix, iy, size, radius, pal.Hidden);
                            if (e > 0f)
                            {
                                float inset = size * 0.25f * (1f - e);
                                ds.FillRoundedRectangle(ix + inset, iy + inset, size - 2f * inset, size - 2f * inset,
                                    radius, radius, Alpha(pal.Revealed, e));
                            }
                        }
                        else
                        {
                            ds.FillRoundedRectangle(ix, iy, size, size, radius, radius, pal.Revealed);
                        }

                        int n = board.AdjacentMines(c);
                        if (n > 0 && e > 0f && _cs >= 14f)
                            ds.DrawText(n.ToString(), cell, Alpha(pal.Numbers[n], e), numFmt);
                        break;
                    }

                    case CellState.Flagged:
                    {
                        // Flags that touch another flag square off the corners facing it,
                        // so a cluster reads as one group.
                        bool fl = IsFlag(x - 1, y), fr = IsFlag(x + 1, y);
                        bool fu = IsFlag(x, y - 1), fd = IsFlag(x, y + 1);
                        if (!(fl || fr || fu || fd))
                        {
                            DrawRaisedTile(ds, pal, ix, iy, size, radius, pal.Hidden);
                        }
                        else
                        {
                            DrawRaisedTileCorners(ds, pal, ix, iy, size,
                                (fl || fu) ? 0f : radius, (fr || fu) ? 0f : radius,
                                (fr || fd) ? 0f : radius, (fl || fd) ? 0f : radius, pal.Hidden);
                        }

                        bool wrong = status == GameStatus.Lost && !board.IsMine(c);
                        var flagColor = wrong ? pal.Critical : pal.Accent;
                        float fs = 1f, fa = 1f;
                        if (_flags.TryGetValue(c, out double fst))
                            Spring((float)((now - fst) / FlagMs), out fs, out fa);
                        DrawTextScaled(ds, FlagGlyph, cell, Alpha(flagColor, fa), iconFmt, fs);
                        break;
                    }

                    default: // Hidden
                    {
                        bool hot = !over && _hover == c;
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

                        DrawRaisedTile(ds, pal, ix, iy, size, radius, fill);

                        if (status == GameStatus.Lost && isMine)
                        {
                            float p = EndT(c, now, LossBaseMs, LossPerCellMs, LossMaxDelayMs, LossDurMs);
                            if (p > 0f)
                            {
                                float k = Ease(p);
                                DrawMine(ds, pal, px, py, k, 0.6f + 0.4f * k);
                            }
                        }
                        else if (wp > 0f)
                        {
                            Spring(wp, out float ws, out float wa);
                            DrawTextScaled(ds, FlagGlyph, cell, Alpha(pal.Accent, wa), iconFmt, ws);
                        }
                        break;
                    }
                }
            }
        }

        // Expanding ring around the mine that was hit. Drawn last so neighbours don't cover it.
        if (status == GameStatus.Lost && _endKind == EndKind.Loss && pulse < 1f && hit is { } hm)
        {
            float cx = (hm.X + 0.5f - _origin.X) * _cs, cy = (hm.Y + 0.5f - _origin.Y) * _cs;
            float rr = _cs * (0.35f + 0.65f * Ease(pulse));
            ds.DrawCircle(cx, cy, rr, Alpha(pal.Critical, 0.55f * (1f - pulse)), 2f);
        }
    }

    private static void DrawRaisedTile(CanvasDrawingSession ds, Palette pal,
        float x, float y, float size, float radius, Color fill)
    {
        ds.FillRoundedRectangle(x, y, size, size, radius, radius, fill);
        ds.DrawRoundedRectangle(x + 0.5f, y + 0.5f, size - 1f, size - 1f, radius, radius, pal.Stroke, 1f);
    }

    /// <summary>Raised tile with an independent radius per corner (used to merge flag clusters).</summary>
    private static void DrawRaisedTileCorners(CanvasDrawingSession ds, Palette pal,
        float x, float y, float size, float tl, float tr, float br, float bl, Color fill)
    {
        using (var body = TilePath(ds, x, y, size, tl, tr, br, bl))
            ds.FillGeometry(body, fill);
        using (var edge = TilePath(ds, x + 0.5f, y + 0.5f, size - 1f,
                   MathF.Max(0f, tl - 0.5f), MathF.Max(0f, tr - 0.5f),
                   MathF.Max(0f, br - 0.5f), MathF.Max(0f, bl - 0.5f)))
            ds.DrawGeometry(edge, pal.Stroke, 1f);
    }

    private static CanvasGeometry TilePath(ICanvasResourceCreator rc, float x, float y, float s,
        float tl, float tr, float br, float bl)
    {
        var pb = new CanvasPathBuilder(rc);
        pb.BeginFigure(x + tl, y);
        pb.AddLine(x + s - tr, y);
        if (tr > 0f) pb.AddArc(new Vector2(x + s, y + tr), tr, tr, 0f, CanvasSweepDirection.Clockwise, CanvasArcSize.Small);
        pb.AddLine(x + s, y + s - br);
        if (br > 0f) pb.AddArc(new Vector2(x + s - br, y + s), br, br, 0f, CanvasSweepDirection.Clockwise, CanvasArcSize.Small);
        pb.AddLine(x + bl, y + s);
        if (bl > 0f) pb.AddArc(new Vector2(x, y + s - bl), bl, bl, 0f, CanvasSweepDirection.Clockwise, CanvasArcSize.Small);
        pb.AddLine(x, y + tl);
        if (tl > 0f) pb.AddArc(new Vector2(x + tl, y), tl, tl, 0f, CanvasSweepDirection.Clockwise, CanvasArcSize.Small);
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private void DrawMine(CanvasDrawingSession ds, Palette pal, float px, float py, float alpha = 1f, float scale = 1f) =>
        ds.FillCircle(px + _cs / 2f, py + _cs / 2f, _cs * 0.22f * scale, Alpha(pal.Mine, alpha));

    /// <summary>The mine you stepped on: critical tint fades in while the tile swells and settles.</summary>
    private void DrawHitMine(CanvasDrawingSession ds, Palette pal,
        float px, float py, float ix, float iy, float size, float radius, float pulse)
    {
        var old = ds.Transform;
        float s = 1f + 0.18f * MathF.Sin(MathF.PI * pulse);
        if (MathF.Abs(s - 1f) > 0.001f)
            ds.Transform = Matrix3x2.CreateScale(s, new Vector2(px + _cs / 2f, py + _cs / 2f)) * old;
        var fill = Mix(pal.Revealed, pal.Critical, Ease(pulse * 4f));
        ds.FillRoundedRectangle(ix, iy, size, size, radius, radius, fill);
        DrawMine(ds, pal, px, py);
        ds.Transform = old;
    }

    private static void DrawTextScaled(CanvasDrawingSession ds, string text,
        Windows.Foundation.Rect cell, Color color, CanvasTextFormat fmt, float scale)
    {
        if (MathF.Abs(scale - 1f) < 0.001f)
        {
            ds.DrawText(text, cell, color, fmt);
            return;
        }
        var old = ds.Transform;
        var center = new Vector2((float)(cell.X + cell.Width / 2), (float)(cell.Y + cell.Height / 2));
        ds.Transform = Matrix3x2.CreateScale(scale, center) * old;
        ds.DrawText(text, cell, color, fmt);
        ds.Transform = old;
    }

    // ---------------- Pointer input ----------------

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        StopInertia();   // grabbing the board stops a glide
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
        var cell = CellAt(p);
        if (_hover != cell) { _hover = cell; _canvas.Invalidate(); }

        if (_gesture == Gesture.None) return;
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
        var p = ToVec(pt.Position);
        float newCs = Math.Clamp(_cs * MathF.Pow(1.1f, pt.Properties.MouseWheelDelta / 120f), MinCell, MaxCell);
        Vector2 worldUnderCursor = _origin + p / _cs;
        _cs = newCs;
        _origin = worldUnderCursor - p / _cs;   // keeps the same cell under the cursor
        ClampOrigin();
        _canvas.Invalidate();
        e.Handled = true;
    }

    // ---------------- Keyboard ----------------

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Space) return;
        if (!_spaceHeld) { _spaceHeld = true; _spaceUsed = false; }
        e.Handled = true;
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Space) return;
        if (_spaceHeld && !_spaceUsed && _vm is not null && _hover is { } c)
        {
            _pending = c;
            try { _vm.Smart(c); }
            finally { _pending = null; }
        }
        _spaceHeld = false;
        e.Handled = true;
    }
}