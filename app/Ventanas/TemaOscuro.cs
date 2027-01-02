using System.Runtime.InteropServices;

namespace PanelEquipos;

/// Estilo oscuro compartido para menus contextuales (ContextMenuStrip) y barra
/// de titulo nativa en Windows 10/11 (DWMWA_USE_IMMERSIVE_DARK_MODE).
internal static class TemaOscuro
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    static readonly ToolStripProfessionalRenderer RendererMenu = new MenuOscuroRenderer();

    public static void AplicarBarraTitulo(Form form)
    {
        if (!form.IsHandleCreated) return;
        int si = 1;
        try
        {
            if (DwmSetWindowAttribute(form.Handle, 20, ref si, sizeof(int)) != 0)
                DwmSetWindowAttribute(form.Handle, 19, ref si, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    public static void Aplicar(ContextMenuStrip menu)
    {
        menu.Renderer = RendererMenu;
        menu.BackColor = Formato.Tarjeta;
        menu.ForeColor = Formato.Texto;
        menu.ShowImageMargin = true;
        foreach (ToolStripItem item in menu.Items)
            item.ForeColor = item.Enabled ? Formato.Texto : Formato.Tenue;
    }

    sealed class TablaMenuOscuro : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Formato.Tarjeta;
        public override Color ImageMarginGradientBegin => Formato.Tarjeta;
        public override Color ImageMarginGradientMiddle => Formato.Tarjeta;
        public override Color ImageMarginGradientEnd => Formato.Tarjeta;
        public override Color MenuBorder => Formato.Borde;
        public override Color MenuItemBorder => Formato.Borde;
        public override Color MenuItemSelected => Formato.PestanaActiva;
        public override Color MenuItemSelectedGradientBegin => Formato.PestanaActiva;
        public override Color MenuItemSelectedGradientEnd => Formato.PestanaActiva;
        public override Color SeparatorDark => Formato.Linea;
        public override Color SeparatorLight => Formato.Linea;
        public override Color CheckBackground => Formato.Atenuar(Formato.Codex, Formato.Tarjeta, 0.22);
        public override Color CheckSelectedBackground => Formato.Atenuar(Formato.Codex, Formato.PestanaActiva, 0.30);
        public override Color CheckPressedBackground => Formato.PestanaActiva;
    }

    sealed class MenuOscuroRenderer : ToolStripProfessionalRenderer
    {
        public MenuOscuroRenderer() : base(new TablaMenuOscuro()) => RoundedEdges = false;

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Formato.Texto : Formato.Tenue;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var p = new Pen(Formato.Linea);
            e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            using var bg = new SolidBrush(Formato.Atenuar(Formato.Verde, Formato.Tarjeta, 0.22));
            e.Graphics.FillRectangle(bg, r);
            using var p = new Pen(Formato.Verde, 1.8f);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.DrawLines(p, new[]
            {
                new Point(r.Left + 3, r.Top + r.Height / 2),
                new Point(r.Left + r.Width / 2 - 1, r.Bottom - 4),
                new Point(r.Right - 3, r.Top + 4),
            });
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item?.Enabled == true ? Formato.Tenue : Formato.Gris;
            base.OnRenderArrow(e);
        }
    }
}
