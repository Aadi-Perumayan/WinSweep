using Windows.UI;
using Windows.UI.ViewManagement;

namespace WinSweep.App;

/// <summary>All colours the board uses. One instance per theme.</summary>
public sealed record Palette(
    Color Hidden, Color Hover, Color Revealed, Color Card, Color Stroke,
    Color Accent, Color Critical, Color Mine, Color[] Numbers)
{
    private static Color C(byte r, byte g, byte b, byte a = 255) => Color.FromArgb(a, r, g, b);

    // Built once. The system accent colour is read at startup.
    public static readonly Palette Dark = new(
        Hidden:   C(58, 58, 62),
        Hover:    C(74, 74, 80),
        Revealed: C(28, 28, 31),
        Card:     C(255, 255, 255, 24),
        Stroke:   C(255, 255, 255, 30),
        Accent:   new UISettings().GetColorValue(UIColorType.AccentLight2),
        Critical: C(255, 99, 97),
        Mine:     C(235, 235, 235),
        Numbers:  new[]
        {
            default(Color),
            C(96, 165, 250), C(74, 222, 128), C(248, 113, 113), C(167, 139, 250),
            C(251, 191, 36), C(45, 212, 191), C(226, 232, 240), C(148, 163, 184),
        });

    public static readonly Palette Light = new(
        Hidden:   C(255, 255, 255),
        Hover:    C(243, 243, 246),
        Revealed: C(226, 226, 231),
        Card:     C(255, 255, 255, 110),
        Stroke:   C(0, 0, 0, 28),
        Accent:   new UISettings().GetColorValue(UIColorType.AccentDark1),
        Critical: C(196, 43, 28),
        Mine:     C(32, 32, 32),
        Numbers:  new[]
        {
            default(Color),
            C(0, 95, 184), C(15, 123, 15), C(196, 43, 28), C(94, 53, 177),
            C(157, 93, 0), C(0, 126, 126), C(60, 60, 60), C(110, 110, 110),
        });
}