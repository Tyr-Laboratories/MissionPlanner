using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.Controls;
using MissionPlanner.GCSViews;
using MissionPlanner.Utilities;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class DarkColorsTests
    {
        [TestInitialize]
        public void Start() => App.Start();

        static string Hex(Color color) => color.ToArgb().ToString("X8");

        // .NET has a class SystemColors too. This is the one that the forms draw with.
        static Color Forms(string name) =>
            (Color) typeof(Graphics).Assembly.GetType("System.Drawing.SystemColors").GetProperty(name).GetValue(null);

        [TestMethod]
        public void TextIsLightOnDark()
        {
            var names = new[] { "Control", "ControlText", "Window", "WindowText" };
            Assert.AreEqual("FF33363A FFF0F0F0 FF26282A FFF0F0F0", string.Join(" ", names.Select(Forms).Select(Hex)));
        }

        [TestMethod]
        public void EdgesAreOneColour()
        {
            foreach (var edge in new[] { "ControlLight", "ControlDark", "ControlDarkDark", "ButtonHighlight", "ButtonShadow", "WindowFrame" })
                Assert.AreEqual("FF5F646B", Hex(Forms(edge)), edge);
        }

        // How far apart two colours are in brightness, from 1 to 21, as the web's rule for readable text (WCAG) has it.
        static double Contrast(Color a, Color b)
        {
            double Bright(Color c) => new[] { c.R / 255.0, c.G / 255.0, c.B / 255.0 }
                .Select(v => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4))
                .Zip(new[] { 0.2126, 0.7152, 0.0722 }, (v, share) => v * share).Sum();
            var both = new[] { Bright(a), Bright(b) }.OrderBy(v => v).ToArray();
            return (both[1] + 0.05) / (both[0] + 0.05);
        }

        [TestMethod]
        public void AMenusTextCanBeReadUnderTheMouseToo()
        {
            var colours = ((ToolStripProfessionalRenderer) ToolStripManager.Renderer).ColorTable;
            foreach (var back in new[] { colours.ToolStripDropDownBackground, colours.ImageMarginGradientEnd,
                         colours.MenuItemSelected, colours.MenuItemSelectedGradientBegin, colours.MenuItemSelectedGradientEnd })
                Assert.IsTrue(Contrast(Forms("MenuText"), back) >= 4.5, back + ": " + Contrast(Forms("MenuText"), back));
        }

        [TestMethod]
        public void ColoursWithNamesStay() => Assert.AreEqual("FFFF0000 FFF0F8FF 00FFFFFF",
            string.Join(" ", new[] { Color.Red, Color.AliceBlue, Color.Transparent }.Select(Hex)));

        // For somebody to look at.
        [TestMethod]
        public void PagesInTheDark()
        {
            foreach (var name in new[] { "FlightData", "FlightPlanner", "HWConfig", "SWConfig", "Simulation" })
            {
                App.Do(() => MainV2.View.ShowScreen(name));
                App.Settle();
                App.Picture("dark-" + name + ".png").Dispose();
            }

            // the map's menu, with the submenu of Add Poi
            App.Do(() => MainV2.View.ShowScreen("FlightData"));
            App.Settle();
            App.X("mousemove 900 400 click 3");
            App.Settle();
            var item = App.Ask(() => FlightData.instance.contextMenuStripMap.Items.Cast<ToolStripItem>().First(i => i.Text.StartsWith("Add Poi")));
            var at = App.Ask(() => item.Owner.RectangleToScreen(item.Bounds));
            App.X("mousemove " + (at.X + 30) + " " + (at.Y + at.Height / 2));
            System.Threading.Thread.Sleep(800);
            App.Picture("dark-menu.png").Dispose();
            App.Do(FlightData.instance.contextMenuStripMap.Close);

            foreach (var (name, open) in new (string, Action)[]
                     {
                         ("file-dialog", () => new OpenFileDialog().ShowDialog()),
                         ("message", () => MessageBox.Show("A plain message.", "Message", MessageBoxButtons.YesNoCancel)),
                         ("box", () => CustomMessageBox.Show("Mission Planner's own message.", "Message", CustomMessageBox.MessageBoxButtons.YesNo))
                     })
            {
                MainV2.instance.BeginInvoke(open);
                App.Settle();
                App.Picture("dark-" + name + ".png").Dispose();
                App.Do(() => Application.OpenForms.Cast<Form>().Last(form => form.Modal).Close());
                App.Settle();
            }

            Assert.AreEqual(1, App.Ask(() => Application.OpenForms.Count));
        }

        // The title, the cross, and a control of each kind.
        [TestMethod]
        public void AWindowIsFlatAndDark()
        {
            Form form = null;
            App.Do(() =>
            {
                form = new Form { Text = "Second window", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(500, 200, 640, 520) };
                var tabs = new TabControl { Bounds = new Rectangle(10, 10, 300, 120) };
                tabs.TabPages.AddRange(new[] { new TabPage("One"), new TabPage("Two") });
                var list = new ListView { Bounds = new Rectangle(330, 10, 280, 120), View = View.Details };
                list.Columns.Add("Name", 120);
                list.Columns.Add("Value", 120);
                for (var i = 0; i < 12; i++)
                    list.Items.Add(new ListViewItem(new[] { "row " + i, i.ToString() }));
                var choice = new ComboBox { Bounds = new Rectangle(10, 150, 140, 22) };
                choice.Items.AddRange(new object[] { "first", "second" });
                choice.SelectedIndex = 0;
                var lines = new ListBox { Bounds = new Rectangle(10, 190, 140, 90) };
                lines.Items.AddRange(Enumerable.Range(0, 20).Select(i => (object) ("line " + i)).ToArray());
                lines.SelectedIndex = 1;
                var tree = new TreeView { Bounds = new Rectangle(170, 190, 140, 90) };
                tree.Nodes.Add("Parent").Nodes.Add("Child");
                tree.ExpandAll();
                form.Controls.AddRange(new Control[]
                {
                    tabs, list, choice, lines, tree, new NumericUpDown { Bounds = new Rectangle(170, 150, 80, 22), Value = 42 },
                    new CheckBox { Bounds = new Rectangle(330, 150, 120, 20), Text = "Ticked", Checked = true },
                    new CheckBox { Bounds = new Rectangle(330, 172, 120, 20), Text = "Not ticked" },
                    new CheckBox { Bounds = new Rectangle(330, 194, 120, 20), Text = "Disabled", Enabled = false },
                    new RadioButton { Bounds = new Rectangle(460, 150, 120, 20), Text = "Chosen", Checked = true },
                    new RadioButton { Bounds = new Rectangle(460, 172, 120, 20), Text = "Not chosen" },
                    new Button { Bounds = new Rectangle(330, 224, 90, 24), Text = "Button" },
                    new Button { Bounds = new Rectangle(430, 224, 90, 24), Text = "Disabled", Enabled = false },
                    new TextBox { Bounds = new Rectangle(330, 258, 190, 22), Text = "A text" },
                    new GroupBox { Bounds = new Rectangle(10, 290, 300, 80), Text = "Group" },
                    new TrackBar { Bounds = new Rectangle(330, 290, 190, 40), Value = 3 },
                    new ProgressBar { Bounds = new Rectangle(330, 340, 190, 18), Value = 60 },
                    new HScrollBar { Bounds = new Rectangle(10, 390, 300, 17) }, new VScrollBar { Bounds = new Rectangle(590, 150, 17, 240) },
                    new DateTimePicker { Bounds = new Rectangle(330, 390, 190, 22) }
                });
                form.Show();
            });
            try
            {
                App.Settle();
                using (var picture = App.Picture("dark-controls.png"))
                {
                    var title = Enumerable.Range(510, 560).Select(x => picture.GetPixel(x, 208)).ToArray();
                    Assert.AreEqual(new SKColor(0x33, 0x36, 0x3A), title.GroupBy(c => c).OrderByDescending(g => g.Count()).First().Key, "the title");
                    var inTitle = Enumerable.Range(0, 630 * 18).Select(i => picture.GetPixel(505 + i % 630, 204 + i / 630)).ToArray();
                    Assert.IsTrue(inTitle.Count(c => c.Red > 0xC0 && c.Green > 0xC0 && c.Blue > 0xC0) is > 40 and < 1200, "the title's text and the cross");
                    // what is light is text, and no field
                    var light = Enumerable.Range(0, 630 * 500).Count(i => picture.GetPixel(505 + i % 630, 225 + i / 630).Red > 0xE0);
                    Assert.IsTrue(light < 630 * 500 * 0.03, light + " light pixels");
                }
            }
            finally
            {
                App.Do(form.Close);
            }
        }
    }
}
