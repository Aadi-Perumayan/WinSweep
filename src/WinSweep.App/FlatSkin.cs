using Microsoft.Graphics.Canvas;
using Windows.UI;
using static WinSweep.App.Fx;

namespace WinSweep.App;

/// <summary>Modern flat look: solid blocks, no strokes, no bevels.</summary>
public sealed class FlatSkin : SkinBase
{
    public override string Name => "Flat";

    private static (float x, float y, float size, float radius) Inner(CellGeom g)
    {
        float half = MathF.Max(1f, g.Size * 0.08f) / 2f;
        return (g.X + half, g.Y + half, g.Size - half * 2f, MathF.Min(6f, g.Size * 0.2f));
    }

    public override void DrawBoardCard(CanvasDrawingSession ds, Palette pal, float x, float y, float w, float h, float cellSize)
    {
        float pad = cellSize * 0.25f;
        ds.FillRoundedRectangle(x - pad, y - pad, w + 2f * pad, h + 2f * pad, 10f, 10f, pal.Card);
    }

    public override void DrawHidden(CanvasDrawingSession ds, Palette pal, CellGeom g, Color fill, Joins joins)
    {
        var (x, y, size, radius) = Inner(g);
        ds.FillRoundedRectangle(x, y, size, size, radius, radius, fill);
    }

    public override void DrawRevealed(CanvasDrawingSession ds, Palette pal, CellGeom g, float progress)
    {
        var (x, y, size, radius) = Inner(g);
        ds.FillRoundedRectangle(x, y, size, size, radius, radius, Alpha(pal.Revealed, 0.55f * progress));
        if (progress < 1f)
        {
            // The block shrinks away and fades as the cell opens.
            float inset = size * 0.5f * progress;
            ds.FillRoundedRectangle(x + inset, y + inset, size - 2f * inset, size - 2f * inset,
                radius, radius, Alpha(pal.Hidden, 1f - progress));
        }
    }

    protected override void FillHitTile(CanvasDrawingSession ds, Palette pal, CellGeom g, Color fill)
    {
        var (x, y, size, radius) = Inner(g);
        ds.FillRoundedRectangle(x, y, size, size, radius, radius, fill);
    }
}