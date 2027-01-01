#if LIBDESKTOP
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Mission Planner's theme colours most things itself, and leaves tabs, scroll bars, arrows, checkboxes, edges and
    /// the frames of its windows to the system's colours. Those are light, with raised edges. These are flat and dark.
    /// </summary>
    public static class DarkColors
    {
        const int Face = 0x33363A;
        const int Text = 0xF0F0F0;
        const int Edge = 0x5F646B;
        const int Inside = 0x26282A;

        /// <summary>Sets the colours, before the first window.</summary>
        public static void Apply()
        {
            Set(Face, "Control", "ButtonFace", "Menu", "MenuBar", "ActiveCaption", "GradientActiveCaption", "InactiveCaption",
                "GradientInactiveCaption");
            Set(Text, "ControlText", "WindowText", "MenuText", "InfoText", "ActiveCaptionText", "InactiveCaptionText");
            // One colour for all edges, so that nothing looks raised.
            Set(Edge, "ControlLight", "ControlDark", "ControlDarkDark", "ButtonHighlight", "ButtonShadow", "WindowFrame");
            // The inside of a checkbox, where the tick is always black.
            Set(0xA8ADB4, "ControlLightLight");
            Set(Inside, "Window", "ScrollBar");
            Set(0x8A8D90, "GrayText");
            Set(0x44484D, "Info");
            ToolStripManager.Renderer = new MenuRenderer();
        }

        static void Set(int rgb, params string[] names)
        {
            foreach (var name in names)
                SystemColors.Set(name, Opaque(rgb));
        }

        static Color Opaque(int rgb)
        {
            return Color.FromArgb(0xFF, Color.FromArgb(rgb));
        }

        /// <summary>
        /// The forms' menus have colours of their own, a light one under the mouse and black arrows, on which the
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
    }
}
#endif
