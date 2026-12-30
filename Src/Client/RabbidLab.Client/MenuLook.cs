using System.Drawing;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>menus in the client's colours</summary>
internal sealed class MenuLook : ToolStripProfessionalRenderer
{
    private readonly Theme theme;

    public MenuLook(Theme theme) : base(new Colors(theme)) => this.theme = theme;

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? theme.Heading : theme.Muted;
        base.OnRenderItemText(e);
    }

    private sealed class Colors : ProfessionalColorTable
    {
        private readonly Theme theme;

        public Colors(Theme theme) => this.theme = theme;

        public override Color ToolStripDropDownBackground => theme.Side;
        public override Color ImageMarginGradientBegin => theme.Side;
        public override Color ImageMarginGradientMiddle => theme.Side;
        public override Color ImageMarginGradientEnd => theme.Side;
        public override Color MenuBorder => theme.Edge;
        public override Color MenuItemBorder => theme.Hover;
        public override Color MenuItemSelected => theme.Hover;
        public override Color SeparatorDark => theme.Line;
        public override Color SeparatorLight => theme.Line;
    }
}
