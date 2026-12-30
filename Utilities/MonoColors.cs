using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using log4net;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Mono draws tabs, scroll bars, arrows, checkboxes and edges itself, in the system's colours, which are the
    /// beige and the raised edges of old Windows. These are flat and dark instead. Mono's own way to change them,
    /// KnownColors.Update, has no effect in Mono 6.8, so they are written into the table that it reads.
    /// </summary>
    public static class MonoColors
    {
        static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        const int Face = 0x33363A;
        const int Text = 0xF0F0F0;
        const int Edge = 0x5F646B;
        const int Inside = 0x26282A;

        /// <summary>
        /// Sets the colours, before the first window. False on anything but a Mono that has the table, which
        /// keeps its colours.
        /// </summary>
        public static bool Apply()
        {
            if (Type.GetType("Mono.Runtime") == null)
                return false;
            try
            {
                const BindingFlags any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                var type = typeof(Color).Assembly.GetType("System.Drawing.KnownColorTable", true);
                type.GetMethod("EnsureColorTable", any)?.Invoke(null, null);
                var table = (int[]) type.GetFields(any).Single(f => f.FieldType == typeof(int[])).GetValue(null);

                Set(table, Face, KnownColor.Control, KnownColor.ButtonFace, KnownColor.Menu);
                Set(table, Text, KnownColor.ControlText, KnownColor.WindowText, KnownColor.MenuText, KnownColor.InfoText);
                // One colour for all edges, so that nothing looks raised.
                Set(table, Edge, KnownColor.ControlLight, KnownColor.ControlDark, KnownColor.ControlDarkDark,
                    KnownColor.ButtonHighlight, KnownColor.ButtonShadow, KnownColor.WindowFrame);
                // The inside of a checkbox, where Mono always draws the tick in black.
                Set(table, 0xA8ADB4, KnownColor.ControlLightLight);
                Set(table, Inside, KnownColor.Window, KnownColor.ScrollBar);
                Set(table, 0x8A8D90, KnownColor.GrayText);
                Set(table, 0x44484D, KnownColor.Info);
                ToolStripManager.Renderer = new MenuRenderer();
                return true;
            }
            catch (Exception ex)
            {
                log.Error("Mono's system colours stay as they are", ex);
                return false;
            }
        }

        static Color Opaque(int rgb)
        {
            return Color.FromArgb(0xFF, Color.FromArgb(rgb));
        }

        /// <summary>
        /// Mono's menus have colours of their own, a light one under the mouse and black arrows, on which the
        /// light text and the dark menu cannot be seen.
        /// </summary>
        class MenuRenderer : ToolStripProfessionalRenderer
        {
            public MenuRenderer() : base(new MenuColors())
            {
                RoundedEdges = false;
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = Opaque(Text);
                base.OnRenderArrow(e);
            }
        }

        class MenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Opaque(Face);
            public override Color ImageMarginGradientBegin => Opaque(Face);
            public override Color ImageMarginGradientMiddle => Opaque(Face);
            public override Color ImageMarginGradientEnd => Opaque(Face);
            public override Color MenuBorder => Opaque(Edge);
            public override Color MenuItemBorder => Opaque(Edge);
            public override Color MenuItemSelected => Opaque(Edge);
            public override Color MenuItemSelectedGradientBegin => Opaque(Edge);
            public override Color MenuItemSelectedGradientEnd => Opaque(Edge);
            public override Color SeparatorDark => Opaque(Edge);
            public override Color SeparatorLight => Opaque(Face);
        }

        static void Set(int[] table, int rgb, params KnownColor[] colours)
        {
            foreach (var colour in colours)
                table[(int) colour] = unchecked((int) 0xFF000000) | rgb;
        }
    }
}
