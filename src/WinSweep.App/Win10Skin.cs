using System.Numerics;
using Microsoft.Graphics.Canvas;
using Windows.UI;
using static WinSweep.App.Fx;

namespace WinSweep.App;

/// <summary>Square, bevelled tiles in the classic Windows style.</summary>
public sealed class Win10Skin : SkinBase
{
    private static readonly Color White = Color.FromArgb(255, 255, 255, 255);
    private static readonly Color Black = Color.FromArgb(255, 0, 0, 0);

    public override string Name => "Windows 10";
    protected override string NumberFont => "Segoe UI";

    public override void DrawBoardCard(CanvasDrawingSession ds, Palette pal, float x, float y, float w, float h, float cellSize)
    {
        float pad = cellSize * 0.15f;
        float cx = x - pad, cy = y - pad, cw = w + 2f * pad, ch = h + 2f * pad;
        ds.FillRectangle(cx, cy, cw, ch, pal.Card);
        ds.DrawRectangle(cx + 0.5f, cy + 0.5f, cw - 1f, ch - 1f, pal.Stroke, 1f);
    }

    public override void DrawHidden(CanvasDrawingSession ds, Palette pal, CellGeom g, Color fill, Joins joins) =>
        Bevel(ds, g, fill);

    public override void DrawRevealed(CanvasDrawingSession ds, Palette pal, CellGeom g, float progress)
    {
        if (progress < 1f)
        {
            Bevel(ds, g, pal.Hidden);   // the raised tile is still showing underneath
            if (progress <= 0f) return;
        }
        ds.FillRectangle(g.X, g.Y, g.Size, g.Size, Alpha(pal.Revealed, progress));
        ds.DrawRectangle(g.X + 0.5f, g.Y + 0.5f, g.Size - 1f, g.Size - 1f, Alpha(pal.Stroke, progress), 1f);
    }

    protected override void FillHitTile(CanvasDrawingSession ds, Palette pal, CellGeom g, Color fill)
    {
        ds.FillRectangle(g.X, g.Y, g.Size, g.Size, fill);
        ds.DrawRectangle(g.X + 0.5f, g.Y + 0.5f, g.Size - 1f, g.Size - 1f, pal.Stroke, 1f);
    }

    public override void DrawMine(CanvasDrawingSession ds, Palette pal, CellGeom g, float alpha, float scale)
    {
        float cx = g.X + g.Size / 2f, cy = g.Y + g.Size / 2f;
        float r = g.Size * 0.2f * scale;
        float spike = r * 1.65f, d = spike * 0.7071f;
        float thick = MathF.Max(1f, g.Size * 0.06f);
        var col = Alpha(pal.Mine, alpha);
        ds.FillCircle(cx, cy, r, col);
        ds.DrawLine(cx - spike, cy, cx + spike, cy, col, thick);
        ds.DrawLine(cx, cy - spike, cx, cy + spike, col, thick);
        ds.DrawLine(cx - d, cy - d, cx + d, cy + d, col, thick);
        ds.DrawLine(cx - d, cy + d, cx + d, cy - d, col, thick);
    }

    /// <summary>A flat square with a light top-left edge and a dark bottom-right edge.</summary>
    private static void Bevel(CanvasDrawingSession ds, CellGeom g, Color fill)
    {
        float x = g.X, y = g.Y, s = g.Size;
        float t = MathF.Max(1f, MathF.Round(s * 0.09f));
        var hi = Mix(fill, White, 0.55f);
        var lo = Mix(fill, Black, 0.50f);
        ds.FillRectangle(x, y, s, s, fill);
        ds.FillRectangle(x, y, s, t, hi);
        ds.FillRectangle(x, y, t, s, hi);
        ds.FillRectangle(x, y + s - t, s, t, lo);
        ds.FillRectangle(x + s - t, y, t, s, lo);
    }
}