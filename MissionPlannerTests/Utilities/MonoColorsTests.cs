using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Utilities;

namespace MissionPlannerTests.Utilities
{
    /// <summary>
    /// The flat, dark system colours. Mono alone lets a program set them.
    /// </summary>
    [TestClass]
    public class MonoColorsTests
    {
        static readonly bool Mono = Type.GetType("Mono.Runtime") != null;

        static uint Argb(Color color)
        {
            return unchecked((uint) color.ToArgb());
        }

        // By its name, since Mission Planner has a SystemColors of its own beside the system's.
        static uint Argb(string system)
        {
            return Argb(Color.FromName(system));
        }

        [TestMethod]
        public void OnlyMonoTakesThem()
        {
            var before = Argb("Control");
            Assert.AreEqual(Mono, MonoColors.Apply());
            if (!Mono)
                Assert.AreEqual(before, Argb("Control"));
        }

        [TestMethod]
        public void TextIsLightOnDark()
        {
            if (!MonoColors.Apply())
                Assert.Inconclusive("not under Mono");
            Assert.AreEqual(0xFF33363Au, Argb("Control"));
            Assert.AreEqual(0xFFF0F0F0u, Argb("ControlText"));
            Assert.AreEqual(0xFF26282Au, Argb("Window"));
            Assert.AreEqual(0xFFF0F0F0u, Argb("WindowText"));
        }

        [TestMethod]
        public void EdgesAreOneColour()
        {
            if (!MonoColors.Apply())
                Assert.Inconclusive("not under Mono");
            foreach (var edge in new[]
            {
                "ControlLight", "ControlDark", "ControlDarkDark", "ButtonHighlight", "ButtonShadow", "WindowFrame"
            })
                Assert.AreEqual(0xFF5F646Bu, Argb(edge), edge);
        }

        // How far apart two colours are in brightness, from 1 to 21, as the web's rule for readable text (WCAG) has it.
        static double Contrast(Color a, Color b)
        {
            Func<Color, double> bright = c => new[] { c.R / 255.0, c.G / 255.0, c.B / 255.0 }
                .Select(v => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4))
                .Zip(new[] { 0.2126, 0.7152, 0.0722 }, (v, share) => v * share).Sum();
            var both = new[] { bright(a), bright(b) }.OrderBy(v => v).ToArray();
            return (both[1] + 0.05) / (both[0] + 0.05);
        }

        [TestMethod]
        public void AMenusTextCanBeReadUnderTheMouseToo()
        {
            if (!MonoColors.Apply())
                Assert.Inconclusive("not under Mono");
            var colours = ((ToolStripProfessionalRenderer) ToolStripManager.Renderer).ColorTable;
            foreach (var back in new[] { colours.ToolStripDropDownBackground, colours.ImageMarginGradientEnd,
                colours.MenuItemSelected, colours.MenuItemSelectedGradientBegin, colours.MenuItemSelectedGradientEnd })
                Assert.IsTrue(Contrast(Color.FromName("MenuText"), back) >= 4.5, back + ": " + Contrast(Color.FromName("MenuText"), back));
        }

        [TestMethod]
        public void ColoursWithNamesStay()
        {
            MonoColors.Apply();
            Assert.AreEqual(0xFFFF0000u, Argb(Color.Red));
            Assert.AreEqual(0xFFF0F8FFu, Argb(Color.AliceBlue));
            Assert.AreEqual(0x00FFFFFFu, Argb(Color.Transparent));
        }

        [TestMethod]
        public void TwiceIsTheSame()
        {
            var first = MonoColors.Apply();
            var control = Argb("Control");
            Assert.AreEqual(first, MonoColors.Apply());
            Assert.AreEqual(control, Argb("Control"));
        }
    }
}
