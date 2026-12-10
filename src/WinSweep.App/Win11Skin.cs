using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;
using static WinSweep.App.Fx;

namespace WinSweep.App;

/// <summary>The Windows 11 look: rounded tiles with a hairline stroke, recessed revealed cells, Fluent icon flag.</summary>
public sealed class Win11Skin : ISkin
{
    private const string IconFont = "Segoe Fluent Icons";
    private const string FlagGlyph = "\uE7C1";

    private float _cs = 32f;
    private CanvasTextFormat? _numFmt, _iconFmt;

    public string Name => "Windows 11";

    public void BeginFrame(float cellSize)
    {
        _cs = cellSize;
        _numFmt = new CanvasTextFormat
        {
            FontFamily = "Segoe UI Variable Display",
            FontSize = cellSize * 0.55f,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            HorizontalAlignment = CanvasHorizontalAlignment.Center,
            VerticalAlignment = CanvasVerticalAlignment.Center,
        };
        _iconFmt = new CanvasTextFormat
        {
            FontFamily = IconFont,
            FontSize = cellSize * 0.5f,
            HorizontalAlignment = CanvasHorizontalAlignment.Center,
            VerticalAlignment = CanvasVerticalAlignment.Center,
        };
    }

    public void EndFrame()
    {
        _numFmt?.Dispose();
        _iconFmt?.Dispose();
        _numFmt = _iconFmt = null;
    }

    // The visible tile is the cell shrunk by a small gap on every side.
    private static (float x, float y, float size, float radius) Inner(CellGeom g)
    {
        float half = MathF.Max(1f, g.Size * 0.06f) / 2f;
        return (g.X + half, g.Y + half, g.Size - half * 2f, MathF.Min(4f, g.Size * 0.15f));
    }

    public void DrawBoardCard(CanvasDrawingSession ds, Palette pal, float x, float y, float w, float h, float cellSize)
    {
        float pad = cellSize * 0.25f;
        float cx = x - pad, cy = y - pad, cw = w + 2f * pad, ch = h + 2f * pad;
        ds.FillRoundedRectangle(cx, cy, cw, ch, 8f, 8f, pal.Card);
        ds.DrawRoundedRectangle(cx + 0.5f, cy + 0.5f, cw - 1f, ch - 1f, 8f, 8f, pal.Stroke, 1f);
    }

    public void DrawHidden(CanvasDrawingSession ds, Palette pal, CellGeom g, Color fill, Joins joins)
    {
        var (x, y, size, radius) = Inner(g);
        if (joins == Joins.None)
        {
            RaisedTile(ds, pal, x, y, size, radius, fill);
            return;
        }

        // A tile touching another flag squares off the corners that face it,
        // so a cluster reads as one group.
        bool l = (joins & Joins.Left) != 0, r = (joins & Joins.Right) != 0;
        bool u = (joins & Joins.Up) != 0, d = (joins & Joins.Down) != 0;
        RaisedTileCorners(ds, pal, x, y, size,
            (l || u) ? 0f : radius, (r || u) ? 0f : radius,
            (r || d) ? 0f : radius, (l || d) ? 0f : radius, fill);
    }

    public void DrawRevealed(CanvasDrawingSession ds, Palette pal, CellGeom g, float progress)
    {
        var (x, y, size, radius) = Inner(g);
        if (progress >= 1f)
        {
            ds.FillRoundedRectangle(x, y, size, size, radius, radius, pal.Revealed);
            return;
        }

        // Mid-reveal: the raised tile stays underneath while the recess grows and fades in on top.
        RaisedTile(ds, pal, x, y, size, radius, pal.Hidden);
        if (progress > 0f)
        {
            float inset = size * 0.25f * (1f - progress);
            ds.FillRoundedRectangle(x + inset, y + inset, size - 2f * inset, size - 2f * inset,
                radius, radius, Alpha(pal.Revealed, progress));
        }
    }

    public void DrawNumber(CanvasDrawingSession ds, Palette pal, CellGeom g, int n, float alpha)
    {
        if (n <= 0 || alpha <= 0f || _cs < 14f || _numFmt is null) return;
        var cell = new Windows.Foundation.Rect(g.X, g.Y, g.Size, g.Size);
        ds.DrawText(n.ToString(), cell, Alpha(pal.Numbers[n], alpha), _numFmt);
    }

    public void DrawFlag(CanvasDrawingSession ds, Palette pal, CellGeom g, Color color, float scale, float alpha)
    {
        if (_iconFmt is null) return;
        var cell = new Windows.Foundation.Rect(g.X, g.Y, g.Size, g.Size);
        var col = Alpha(color, alpha);
        if (MathF.Abs(scale - 1f) < 0.001f)
        {
            ds.DrawText(FlagGlyph, cell, col, _iconFmt);
            return;
        }
        var old = ds.Transform;
        var center = new Vector2(g.X + g.Size / 2f, g.Y + g.Size / 2f);
        ds.Transform = Matrix3x2.CreateScale(scale, center) * old;
        ds.DrawText(FlagGlyph, cell, col, _iconFmt);
        ds.Transform = old;
    }

    public void DrawMine(CanvasDrawingSession ds, Palette pal, CellGeom g, float alpha, float scale) =>
        ds.FillCircle(g.X + g.Size / 2f, g.Y + g.Size / 2f, g.Size * 0.22f * scale, Alpha(pal.Mine, alpha));

    public void DrawHitMine(CanvasDrawingSession ds, Palette pal, CellGeom g, float pulse)
    {
        var (x, y, size, radius) = Inner(g);
        var old = ds.Transform;
        float s = 1f + 0.18f * MathF.Sin(MathF.PI * pulse);
        if (MathF.Abs(s - 1f) > 0.001f)
            ds.Transform = Matrix3x2.CreateScale(s, new Vector2(g.X + g.Size / 2f, g.Y + g.Size / 2f)) * old;
        var fill = Mix(pal.Revealed, pal.Critical, Ease(pulse * 4f));
        ds.FillRoundedRectangle(x, y, size, size, radius, radius, fill);
        DrawMine(ds, pal, g, 1f, 1f);
        ds.Transform = old;
    }

    // ---------------- Tile shapes ----------------

    private static void RaisedTile(CanvasDrawingSession ds, Palette pal,
        float x, float y, float size, float radius, Color fill)
    {
        ds.FillRoundedRectangle(x, y, size, size, radius, radius, fill);
        ds.DrawRoundedRectangle(x + 0.5f, y + 0.5f, size - 1f, size - 1f, radius, radius, pal.Stroke, 1f);
    }

    /// <summary>Raised tile with an independent radius per corner.</summary>
    private static void RaisedTileCorners(CanvasDrawingSession ds, Palette pal,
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
}