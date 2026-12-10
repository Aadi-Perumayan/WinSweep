using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;
using static WinSweep.App.Fx;

namespace WinSweep.App;

/// <summary>Shared drawing for skins that use the same number font, flag glyph and mine dot.</summary>
public abstract class SkinBase : ISkin
{
    private const string IconFont = "Segoe Fluent Icons";
    private const string FlagGlyph = "\uE7C1";

    private CanvasTextFormat? _numFmt, _iconFmt;

    protected float Cs { get; private set; } = 32f;
    protected virtual string NumberFont => "Segoe UI Variable Display";

    public abstract string Name { get; }

    public void BeginFrame(float cellSize)
    {
        Cs = cellSize;
        _numFmt = new CanvasTextFormat
        {
            FontFamily = NumberFont,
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

    public abstract void DrawBoardCard(CanvasDrawingSession ds, Palette pal, float x, float y, float w, float h, float cellSize);
    public abstract void DrawHidden(CanvasDrawingSession ds, Palette pal, CellGeom g, Color fill, Joins joins);
    public abstract void DrawRevealed(CanvasDrawingSession ds, Palette pal, CellGeom g, float progress);

    /// <summary>Fills the tile under the mine you stepped on.</summary>
    protected abstract void FillHitTile(CanvasDrawingSession ds, Palette pal, CellGeom g, Color fill);

    public void DrawNumber(CanvasDrawingSession ds, Palette pal, CellGeom g, int n, float alpha)
    {
        if (n <= 0 || alpha <= 0f || Cs < 14f || _numFmt is null) return;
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

    public virtual void DrawMine(CanvasDrawingSession ds, Palette pal, CellGeom g, float alpha, float scale) =>
        ds.FillCircle(g.X + g.Size / 2f, g.Y + g.Size / 2f, g.Size * 0.22f * scale, Alpha(pal.Mine, alpha));

    public void DrawHitMine(CanvasDrawingSession ds, Palette pal, CellGeom g, float pulse)
    {
        var old = ds.Transform;
        float s = 1f + 0.18f * MathF.Sin(MathF.PI * pulse);
        if (MathF.Abs(s - 1f) > 0.001f)
            ds.Transform = Matrix3x2.CreateScale(s, new Vector2(g.X + g.Size / 2f, g.Y + g.Size / 2f)) * old;
        FillHitTile(ds, pal, g, Mix(pal.Revealed, pal.Critical, Ease(pulse * 4f)));
        DrawMine(ds, pal, g, 1f, 1f);
        ds.Transform = old;
    }
}

/// <summary>Maps the names saved in state.json (and the radio button order) to skins.</summary>
public static class Skins
{
    // Order matches the "Look" radio buttons in MainPage.xaml.
    private static readonly string[] Keys = { "Win11", "Win10", "Flat" };

    public static ISkin Create(string? key) => key switch
    {
        "Win10" => new Win10Skin(),
        "Flat"  => new FlatSkin(),
        _       => new Win11Skin(),
    };

    public static int IndexOf(string? key)
    {
        int i = Array.IndexOf(Keys, key);
        return i < 0 ? 0 : i;
    }

    public static string KeyAt(int index) =>
        index >= 0 && index < Keys.Length ? Keys[index] : Keys[0];
}