using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;

namespace MissionPlannerLinux.Tests
{
    // Finds texts of the pages that are cut off, or that lie over another control. It does not see the HUD, a text that
    // a page draws itself, a value that comes in flight, or the texts of lists, tabs, frames and menus.
    [TestClass]
    public class PageTextTests
    {
        [DllImport("libc")]
        static extern int setenv(string name, string value, int overwrite);

        // The pages were laid out for fonts of Windows, and PAGE_FONTS names fontconfig's file that says which stand in
        // for them. .NET's own way to set a variable does not reach a C library.
        public static void TakeTheirFonts()
        {
            var fonts = Environment.GetEnvironmentVariable("PAGE_FONTS");
            Assert.IsNotNull(fonts, "PAGE_FONTS is not set");
            setenv("FONTCONFIG_FILE", fonts, 1);
        }

        [ClassInitialize]
        public static void Start(TestContext context)
        {
            TakeTheirFonts();
            App.Start();
            // as on a screen of 1920 x 1080 under a desktop's bar and the window's own
            App.X("windowsize " + App.Window + " 1920 994");
            App.Settle();
        }

        [TestMethod]
        public void NoTextIsCutOffOrCovered()
        {
            var found = new List<string>();
            var pages = typeof(MainV2).Assembly.GetTypes()
                .Where(t => typeof(UserControl).IsAssignableFrom(t) && !t.IsAbstract && (t.Namespace ?? "").StartsWith("MissionPlanner.GCSViews") &&
                            t.GetConstructor(Type.EmptyTypes) != null).OrderBy(t => t.Name).ToArray();
            App.Do(() =>
            {
                using (var canvas = MainV2.instance.CreateGraphics())
                    foreach (var type in pages)
                        try
                        {
                            Check(type.Name, Open(type), canvas, found);
                        }
                        catch (Exception e)
                        {
                            found.Add("CLOSED\t" + type.Name + "\t" + (e.InnerException ?? e));
                        }
            });
            File.WriteAllLines(Path.Combine(Environment.GetEnvironmentVariable("PICTURES") ?? ".", "page-texts.txt"),
                found.Append(pages.Length + " pages"));

            var meant = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "meant.txt"))
                .Select(line => line.Split('#')[0].Trim()).Where(line => line != "").ToArray();
            string Name(string fault) => string.Join(" ", fault.Split('\t').Skip(1).Take(2));
            Assert.AreEqual("", string.Join("\n", found.Where(fault => !meant.Contains(Name(fault)))), "texts without room");
            Assert.AreEqual("", string.Join("\n", meant.Except(found.Select(Name))), "it does not look where it should");
        }

        // The lists of parameters are made of these two. What is below the description is hidden until the first paint.
        [TestMethod]
        public void ALongDescriptionHasRoom()
        {
            var description = string.Join("\n", Enumerable.Range(1, 8).Select(i => "line " + i + " of what this does"));
            Form form = null;
            App.Do(() =>
            {
                var range = new MissionPlanner.Controls.RangeControl("RANGE", description, "Range", 1, 1, 0, 90, "45") { Location = new Point(10, 10) };
                var values = new MissionPlanner.Controls.ValuesControl { LabelText = "Values", DescriptionText = description, Location = new Point(10, 250) };
                values.ComboBoxControl.Items.Add("Disabled");
                values.ComboBoxControl.SelectedIndex = 0;
                form = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(400, 200, 600, 500) };
                form.Controls.AddRange(new Control[] { range, values });
                form.Show();
            });
            App.Settle();
            App.Picture("descriptions.png").Dispose();
            var said = App.Ask(() => string.Join("\n", form.Controls.Cast<Control>().SelectMany(control =>
            {
                var bottom = 15 + TextRenderer.MeasureText(description, control.Font).Height;
                return control.Controls.Cast<Control>().Where(c => c.Top > 20 && c.Visible && (c.Top < bottom || c.Bottom > control.Height))
                    .Select(c => control.GetType().Name + " " + c.Name + " " + c.Bounds + " description to " + bottom + " height " + control.Height);
            })));
            App.Do(form.Close);
            Assert.AreEqual("", said);
        }

        // The main window has made two pages itself, in fields with their names. The others are made here, in a window
        // that is never shown.
        static Control Open(Type type)
        {
            var field = typeof(MainV2).GetField(type.Name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (field != null && field.FieldType == type && field.GetValue(MainV2.instance) is Control made)
            {
                // it is laid out only once it is opened, so one that is not gets its size here
                if (made.Parent == null)
                    made.Size = new Size(1920, 910);
                return made;
            }

            var page = (Control) Activator.CreateInstance(type);
            var window = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1200, 800) };
            window.Controls.Add(page);
            page.PerformLayout();
            return page;
        }

        static void Check(string page, Control parent, Graphics canvas, List<string> found)
        {
            var children = parent.Controls.Cast<Control>().ToArray();
            foreach (var child in children)
            {
                if (HasText(child) && (!child.AutoSize && child.Width > 4 && IsCut(child, canvas) || GoesOut(child, parent, canvas)))
                    found.Add("CUT\t" + page + "\t" + child.Name + "\t" + OneLine(child.Text));
                Check(page, child, canvas, found);
            }

            for (var i = 0; i < children.Length; i++)
                for (var j = i + 1; j < children.Length; j++)
                    if (Overlap(children[i], children[j]))
                        found.Add("OVER\t" + page + "\t" + children[i].Name + "+" + children[j].Name + "\t" +
                                  OneLine(children[i].Text) + " | " + OneLine(children[j].Text));
        }

        // Visible is false for all that is on a page which is not open, so this asks for the control's own setting.
        static readonly FieldInfo shown = typeof(Control).GetField("is_visible", BindingFlags.Instance | BindingFlags.NonPublic);

        static bool IsShown(Control c) => (bool) shown.GetValue(c);

        // Mission Planner's own label, which is not one of Windows Forms'. It draws one line.
        static bool IsMyLabel(Control c) => c.GetType().Name == "MyLabel";

        static bool HasText(Control c) => (c is Label || c is ButtonBase || IsMyLabel(c)) && !string.IsNullOrWhiteSpace(c.Text);

        // Text wraps at the control's width, so it is cut off when its lines are higher than the control, or when one
        // word is wider.
        static bool IsCut(Control c, Graphics canvas)
        {
            if (IsMyLabel(c))
                return canvas.MeasureString(c.Text, c.Font).Width - 3 > c.Width + 2;
            var width = Math.Max(1, c.Width - (c is CheckBox || c is RadioButton ? 17 : 2));
            var lines = canvas.MeasureString(c.Text, c.Font, width);
            // it adds a margin of about 3 to a single word
            var word = c.Text.Split(' ', '\n').Max(w => canvas.MeasureString(w, c.Font).Width) - 3;
            return lines.Height > c.Height + 3 || word > width + 2;
        }

        // A text that goes out of the control it is on is cut off there, unless that one scrolls or grows with it.
        static bool GoesOut(Control c, Control parent, Graphics canvas)
        {
            if (parent is ScrollableControl { AutoScroll: true } || parent.AutoSize && parent.Dock == DockStyle.None || parent.Width < 8 || !IsShown(c))
                return false;
            var width = c.AutoSize ? c.Width : Math.Min(c.Width, (int) canvas.MeasureString(c.Text, c.Font).Width);
            var right = !(c is ButtonBase) ? c.Left + width : c.Left + (c.Width + width) / 2;
            return right > parent.ClientSize.Width + 4 || c.Top + c.Font.Height > parent.ClientSize.Height + 4;
        }

        static bool Overlap(Control a, Control b)
        {
            // One that is hidden may take turns with the other. Its own text is checked all the same.
            if (!HasText(a) && !HasText(b) || !IsShown(a) || !IsShown(b) || IsBackground(a) || IsBackground(b))
                return false;
            var shared = Rectangle.Intersect(a.Bounds, b.Bounds);
            return shared.Width > 3 && shared.Height > 4;
        }

        static bool IsBackground(Control c) => c.Dock != DockStyle.None || c is Panel || c is GroupBox || c is PictureBox;

        static string OneLine(string text) => (text ?? "").Replace("\r", "").Replace("\n", " ").Replace("\t", " ");
    }
}
