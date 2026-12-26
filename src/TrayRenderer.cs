using System.Drawing;
using System.Windows.Forms;

namespace Pconnect;

// Keep the native menu, keyboard navigation and scrolling for long profile lists.
sealed class TrayRenderer : ToolStripProfessionalRenderer
{
    static Color FromRgb(int rgb) => Color.FromArgb(unchecked((int)0xFF000000) | rgb);
    static readonly Color Surface = FromRgb(0x1B1D2B);
    static readonly Color Edge = FromRgb(0x3D4057);
    static readonly Color Highlight = FromRgb(0x34374B);

    sealed class Palette : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuBorder => Edge;
        public override Color MenuItemSelected => Highlight;
        public override Color MenuItemBorder => Highlight;
        public override Color MenuItemPressedGradientBegin => Highlight;
        public override Color MenuItemPressedGradientMiddle => Highlight;
        public override Color MenuItemPressedGradientEnd => Highlight;
        public override Color SeparatorDark => Edge;
        public override Color SeparatorLight => Edge;
        public override Color CheckBackground => Surface;
        public override Color CheckSelectedBackground => Highlight;
        public override Color CheckPressedBackground => Highlight;
    }

    public TrayRenderer() : base(new Palette()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? FromRgb(0xF6F5FD) : FromRgb(0xB0B2C7);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = FromRgb(0xC6C8DF);
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        if (r.Width <= 0 || r.Height <= 0) return;
        var state = e.Graphics.Save();
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(FromRgb(0x70E7C3), System.Math.Max(1.6f, r.Height / 9f));
        e.Graphics.DrawLines(pen, new PointF[] {
            new(r.Left + r.Width * .15f, r.Top + r.Height * .5f),
            new(r.Left + r.Width * .40f, r.Top + r.Height * .75f),
            new(r.Left + r.Width * .87f, r.Top + r.Height * .23f)
        });
        e.Graphics.Restore(state);
    }
}
