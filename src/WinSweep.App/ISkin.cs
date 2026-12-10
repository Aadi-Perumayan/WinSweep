using Microsoft.Graphics.Canvas;
using Windows.UI;

namespace WinSweep.App;

/// <summary>Where one cell sits on screen: its top-left corner and side length, in DIPs.</summary>
public readonly record struct CellGeom(float X, float Y, float Size);

/// <summary>Which sides of a flagged cell touch another flag.</summary>
[Flags]
public enum Joins { None = 0, Left = 1, Right = 2, Up = 4, Down = 8 }

/// <summary>
/// A "look" for the board. BoardView decides WHAT to draw and WHEN (state, animation progress);
/// a skin decides HOW it looks. Light/Dark is separate: it arrives through the Palette.
/// </summary>
public interface ISkin
{
    string Name { get; }

    /// <summary>Called once per frame before any cell is drawn. Create per-frame resources here.</summary>
    void BeginFrame(float cellSize);

    /// <summary>Called once per frame after the last cell. Dispose per-frame resources here.</summary>
    void EndFrame();

    /// <summary>The panel behind a fixed-size board. x, y, w, h describe the cell area only.</summary>
    void DrawBoardCard(CanvasDrawingSession ds, Palette pal, float x, float y, float w, float h, float cellSize);

    /// <summary>An unrevealed (raised) tile. fill already includes hover, press and win tints.</summary>
    void DrawHidden(CanvasDrawingSession ds, Palette pal, CellGeom g, Color fill, Joins joins);

    /// <summary>A revealed (recessed) cell. progress is 0..1; below 1 it is mid-reveal.</summary>
    void DrawRevealed(CanvasDrawingSession ds, Palette pal, CellGeom g, float progress);

    void DrawNumber(CanvasDrawingSession ds, Palette pal, CellGeom g, int n, float alpha);

    void DrawFlag(CanvasDrawingSession ds, Palette pal, CellGeom g, Color color, float scale, float alpha);

    void DrawMine(CanvasDrawingSession ds, Palette pal, CellGeom g, float alpha, float scale);

    /// <summary>The mine you stepped on. pulse is 0..1 over the loss animation.</summary>
    void DrawHitMine(CanvasDrawingSession ds, Palette pal, CellGeom g, float pulse);
}

/// <summary>Small colour and easing helpers shared by BoardView and the skins.</summary>
public static class Fx
{
    /// <summary>Decelerating ease-out, close to Fluent's "decelerate" curve. Input is clamped to 0..1.</summary>
    public static float Ease(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float u = 1f - t;
        return 1f - u * u * u;
    }

    public static Color Alpha(Color c, float a) =>
        Color.FromArgb((byte)(c.A * Math.Clamp(a, 0f, 1f)), c.R, c.G, c.B);

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }
}