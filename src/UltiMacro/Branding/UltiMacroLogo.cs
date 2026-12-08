using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static UltiMacro.Branding.Animator;

namespace UltiMacro.Branding;

// ============================================================================================
// UltiMacro: rose→fuchsia squircle, a keycap with a play button, three recorded-step dots below.
// ============================================================================================
public sealed class UltiMacroLogo : BrandLogo
{
    public override string Name => "UltiMacro";
    public override string Subtitle => "MACROS · HOTKEYS · AUTOMATION";
    public override string Tagline => "Record it once. Replay it anytime.";
    public override Color A => C(0xFFF43F5E);
    public override Color B => C(0xFF9333EA);

    static Geometry CapBase => RR(62, 40, 132, 132, 30);
    static Geometry CapFace => RR(76, 46, 104, 106, 22);
    static Geometry Play => Poly(new(114, 78), new(114, 120), new(148, 99));
    Brush PlayBrush => Grad(0xFFF43F5E, 0xFFA21CAF, 90);
    static readonly double[] DotX = [98, 128, 158];
    const double DotY = 204, DotR = 10;

    protected override void DrawGlyph(DrawingGroup g, bool detailed)
    {
        if (!detailed)
        {
            Fill(g, Solid(0xFFFFFFFF), RR(48, 40, 160, 150, 34));
            Fill(g, PlayBrush, Poly(new(104, 72), new(104, 158), new(170, 115)));
            return;
        }
        Fill(g, Solid(0xFFE7D9F0), CapBase);
        Fill(g, F(new LinearGradientBrush(C(0xFFFFFFFF), C(0xFFF6EEFA), 90)), CapFace);
        Fill(g, PlayBrush, Play, P(PlayBrush, 8));
        for (int i = 0; i < 3; i++)
            Fill(g, i == 2 ? Grad(0xFFFDE68A, 0xFFFBBF24) : Solid(0xE6FFFFFF), Circle(DotX[i], DotY, DotR));
    }

    public override void BuildGlyph(Canvas c, Animator a)
    {
        // keycap drops in, then gets pressed once
        var cap = Layer(c, new TranslateTransform(0, -240), 0);
        Shape(cap, CapBase, Solid(0xFFE7D9F0));
        var face = Layer(cap, new TranslateTransform(0, 0));
        Shape(face, CapFace, F(new LinearGradientBrush(C(0xFFFFFFFF), C(0xFFF6EEFA), 90)));
        var play = Shape(face, Play, PlayBrush, PlayBrush, 8, new ScaleTransform(0, 0, 128, 99));
        a.Add(cap, "Opacity", 0, 1, 0.28, 0.12);
        a.Add(cap, "RenderTransform.Y", -240, 0, 0.28, 0.55, Back(0.5));
        a.Add(face, "RenderTransform.Y", 0, 7, 0.90, 0.09, In);
        a.Add(face, "RenderTransform.Y", 7, 0, 0.99, 0.25, Back(1.2));
        a.Add(play, "RenderTransform.ScaleX", 0, 1, 0.98, 0.5, Elastic(1, 3));
        a.Add(play, "RenderTransform.ScaleY", 0, 1, 0.98, 0.5, Elastic(1, 3));
        // recorded steps light up one after another
        for (int i = 0; i < 3; i++)
        {
            var dot = Shape(c, Circle(DotX[i], DotY, DotR), i == 2 ? Grad(0xFFFDE68A, 0xFFFBBF24) : Solid(0xE6FFFFFF), null, 0,
                new ScaleTransform(0, 0, DotX[i], DotY));
            double b = 0.62 + i * 0.11;
            a.Add(dot, "RenderTransform.ScaleX", 0, 1, b, 0.35, Back(1.4));
            a.Add(dot, "RenderTransform.ScaleY", 0, 1, b, 0.35, Back(1.4));
        }
    }
}
