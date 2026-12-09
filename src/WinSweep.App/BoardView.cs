using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;
using WinSweep.Core;
using WinSweep.ViewModels;

namespace WinSweep.App;

/// <summary>Draws the board on one Win2D canvas and turns mouse/keyboard input into ViewModel calls.</summary>
public sealed class BoardView : UserControl
{
    private const float MinCell = 12f, MaxCell = 96f, DragThreshold = 5f;
    private const string IconFont = "Segoe Fluent Icons";
    private const string FlagGlyph = "\uE7C1";

    // Placeholder palette (the Fluent pass will replace this).
    private static readonly Color HiddenFill  = Color.FromArgb(255, 68, 68, 72);
    private static readonly Color HoverFill   = Color.FromArgb(255, 86, 86, 92);
    private static readonly Color RevealFill  = Color.FromArgb(255, 30, 30, 33);
    private static readonly Color CardFill    = Color.FromArgb(70, 255, 255, 255);
    private static readonly Color Accent      = Color.FromArgb(255, 96, 205, 255);
    private static readonly Color Critical    = Color.FromArgb(255, 220, 70, 60);
    private static readonly Color MineColor   = Color.FromArgb(255, 235, 235, 235);
    private static readonly Color[] NumberColors =
    {
        default,
        Color.FromArgb(255, 96, 165, 250),  // 1
        Color.FromArgb(255, 74, 222, 128),  // 2
        Color.FromArgb(255, 248, 113, 113), // 3
        Color.FromArgb(255, 167, 139, 250), // 4
        Color.FromArgb(255, 251, 191, 36),  // 5
        Color.FromArgb(255, 45, 212, 191),  // 6
        Color.FromArgb(255, 226, 232, 240), // 7
        Color.FromArgb(255, 148, 163, 184), // 8
    };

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
        _root.PointerCanceled += (_, _) => _gesture = Gesture.None;
        _root.PointerCaptureLost += (_, _) => _gesture = Gesture.None;
        _root.PointerExited += (_, _) => { _hover = null; _canvas.Invalidate(); };
        _root.PointerWheelChanged += OnWheel;

        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;
        LostFocus += (_, _) => _spaceHeld = false;
    }

    public void Attach(GameViewModel vm)
    {
        _vm = vm;
        _needsFit = true;
        vm.Changed += _ => _canvas.Invalidate();
        _canvas.Invalidate();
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

        var board = _vm.Board;
        if (!ReferenceEquals(board, _lastBoard)) { _lastBoard = board; _needsFit = true; }
        if (_needsFit) { Fit(board, w, h); _needsFit = false; }

        var ds = args.DrawingSession;
        var fixedBoard = board as FixedBoard;

        // Card behind a fixed-size board.
        if (fixedBoard is not null)
        {
            float pad = _cs * 0.25f;
            ds.FillRoundedRectangle(
                -_origin.X * _cs - pad, -_origin.Y * _cs - pad,
                fixedBoard.Width * _cs + 2 * pad, fixedBoard.Height * _cs + 2 * pad,
                8f, 8f, CardFill);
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
                        if (board.HitMine == c)
                        {
                            ds.FillRoundedRectangle(ix, iy, size, size, radius, radius, Critical);
                            DrawMine(ds, px, py);
                        }
                        else
                        {
                            ds.FillRoundedRectangle(ix, iy, size, size, radius, radius, RevealFill);
                            int n = board.AdjacentMines(c);
                            if (n > 0 && _cs >= 14f)
                                ds.DrawText(n.ToString(), cell, NumberColors[n], numFmt);
                        }
                        break;

                    case CellState.Flagged:
                        ds.FillRoundedRectangle(ix, iy, size, size, radius, radius, HiddenFill);
                        bool wrong = status == GameStatus.Lost && !board.IsMine(c);
                        ds.DrawText(FlagGlyph, cell, wrong ? Critical : Accent, iconFmt);
                        break;

                    default: // Hidden
                        bool hot = !over && _hover == c;
                        ds.FillRoundedRectangle(ix, iy, size, size, radius, radius, hot ? HoverFill : HiddenFill);
                        if (status == GameStatus.Lost && board.IsMine(c)) DrawMine(ds, px, py);
                        else if (status == GameStatus.Won && board.IsMine(c))
                            ds.DrawText(FlagGlyph, cell, Accent, iconFmt);
                        break;
                }
            }
        }
    }

    private void DrawMine(CanvasDrawingSession ds, float px, float py) =>
        ds.FillCircle(px + _cs / 2f, py + _cs / 2f, _cs * 0.22f, MineColor);

    // ---------------- Pointer input ----------------

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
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
        _downPos = _lastPos = ToVec(pt.Position);
        _moved = false;
        _root.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = ToVec(e.GetCurrentPoint(_root).Position);

        var cell = CellAt(p);
        if (_hover != cell) { _hover = cell; _canvas.Invalidate(); }

        if (_gesture == Gesture.None) return;

        if (!_moved && Vector2.Distance(p, _downPos) > DragThreshold) _moved = true;

        if (_moved && _gesture is Gesture.Right or Gesture.SpacePan)
        {
            _origin -= (p - _lastPos) / _cs;
            ClampOrigin();
            _canvas.Invalidate();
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

        if (moved || _vm is null) return; // a drag never clicks

        switch (g)
        {
            case Gesture.Left:   _vm.Primary(cell); break;
            case Gesture.Right:  _vm.Flag(cell);    break;
            case Gesture.Middle: _vm.Chord(cell);   break;
        }
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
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
        if (_spaceHeld && !_spaceUsed && _vm is not null && _hover is { } c) _vm.Smart(c);
        _spaceHeld = false;
        e.Handled = true;
    }
}