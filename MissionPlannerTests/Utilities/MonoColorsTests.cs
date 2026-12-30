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

        [TestMethod]
        public void OnlyMonoTakesThem()
        {
            var before = Argb(SystemColors.Control);
            Assert.AreEqual(Mono, MonoColors.Apply());
            if (!Mono)
                Assert.AreEqual(before, Argb(SystemColors.Control));
        }

        [TestMethod]
        public void TextIsLightOnDark()
        {
            if (!MonoColors.Apply())
                Assert.Inconclusive("not under Mono");
            Assert.AreEqual(0xFF33363Au, Argb(SystemColors.Control));
            Assert.AreEqual(0xFFF0F0F0u, Argb(SystemColors.ControlText));
            Assert.AreEqual(0xFF26282Au, Argb(SystemColors.Window));
            Assert.AreEqual(0xFFF0F0F0u, Argb(SystemColors.WindowText));
        }

        [TestMethod]
        public void EdgesAreOneColour()
        {
            if (!MonoColors.Apply())
                Assert.Inconclusive("not under Mono");
            foreach (var edge in new[]
            {
                SystemColors.ControlLight, SystemColors.ControlDark, SystemColors.ControlDarkDark,
                SystemColors.ButtonHighlight, SystemColors.ButtonShadow, SystemColors.WindowFrame
            })
                Assert.AreEqual(0xFF5F646Bu, Argb(edge), edge.Name);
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
            var control = Argb(SystemColors.Control);
            Assert.AreEqual(first, MonoColors.Apply());
            Assert.AreEqual(control, Argb(SystemColors.Control));
        }
    }
}
