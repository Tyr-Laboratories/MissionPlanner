using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class TypefaceTests
    {
        Func<string, SKTypeface> ask;

        [TestInitialize]
        public void Forget()
        {
            ask = Typefaces.Ask;
            Typefaces.Known.Clear();
        }

        [TestCleanup]
        public void AskAgain()
        {
            Typefaces.Ask = ask;
            Typefaces.Known.Clear();
        }

        [TestMethod]
        public void SameNameIsAskedOnce()
        {
            var asked = 0;
            Typefaces.Ask = name =>
            {
                if (name == "Arial")
                    asked++;
                return ask(name);
            };
            for (var i = 0; i < 1000; i++)
                new Font("Arial", 10).Dispose();
            Assert.AreEqual(1, asked);
        }

        void OnlyLiberationSans() => Typefaces.Ask = name => name == "Liberation Sans" ? ask(name) : null;

        [TestMethod]
        public void AFontWithoutANameIsNeverGiven()
        {
            OnlyLiberationSans();
            foreach (var name in new[] { "", null, "No Such Font" })
                Assert.AreEqual("Liberation Sans", Typefaces.Find(name)?.FamilyName, "for " + name);
            Assert.AreEqual("Liberation Sans", Typefaces.Default?.FamilyName);
        }

        [TestMethod]
        public void TextHasASize()
        {
            using (var font = new Font("", 10))
            {
                var size = TextRenderer.MeasureText("Abc", font);
                Assert.IsTrue(size.Width > 0 && size.Height > 0, size.ToString());
            }
        }
    }
}
