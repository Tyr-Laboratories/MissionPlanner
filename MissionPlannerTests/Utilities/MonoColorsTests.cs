using System;
using System.Drawing;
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
