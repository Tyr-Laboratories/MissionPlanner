using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.Controls.BackstageView;
using MissionPlanner.GCSViews;
using MissionPlanner.Utilities;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class WindowTests
    {
        [TestInitialize]
        public void Start()
        {
            App.Start();
            App.Do(() => MainV2.View.ShowScreen("FlightData"));
            App.Settle();
        }

        // It names the version, and the connected aircraft's firmware.
        [TestMethod]
        public void TheWindowHasTheMainFormsTitle()
        {
            string Title() => App.Run("xdotool", "getwindowname " + App.Window).Trim();
            var before = App.Ask(() => MainV2.instance.Text);
            App.Wait(() => Title() == before, 5, Title());
            App.Do(() => MainV2.instance.Text = before + " ArduPlane \u00e9");
            App.Wait(() => Title() == before + " ArduPlane \u00e9", 5, Title());
            App.Do(() => MainV2.instance.Text = before);
        }

        [TestMethod]
        public void ThePageFillsTheWindow()
        {
            var at = App.Run("xdotool", "getwindowgeometry " + App.Window);
            StringAssert.Contains(at, "Geometry: 1920x1080");
            using (var picture = App.Picture("window.png"))
                Assert.IsTrue(picture.Pixels.Distinct().Count() > 500, "the page is empty");
            var page = App.Ask(() => FlightData.instance.RectangleToScreen(FlightData.instance.ClientRectangle));
            Assert.IsTrue(page.Left <= 0 && page.Right >= 1920 && page.Bottom >= 1080 && page.Right < 1930 && page.Bottom < 1090,
                page.ToString());
        }

        // Opens a small form with two text boxes over the page.
        static void WithBoxes(Action<TextBox, TextBox> test)
        {
            TextBox first = null, second = null;
            Form form = null;
            App.Do(() =>
            {
                form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(600, 400), ClientSize = new Size(300, 120) };
                first = new TextBox { Bounds = new Rectangle(20, 20, 200, 20) };
                second = new TextBox { Bounds = new Rectangle(20, 60, 200, 20) };
                form.Controls.AddRange(new Control[] { first, second });
                form.Show();
            });
            try
            {
                App.Settle();
                test(first, second);
            }
            finally
            {
                App.Run("setxkbmap", "us");
                App.Do(form.Close);
            }
        }

        static void Reads(string text, Control control, string what = "")
        {
            string Text() => App.Ask(() => control.Text);
            SpinWait.SpinUntil(() =>
            {
                Thread.Sleep(20);
                return Text() == text;
            }, 5000);
            Assert.AreEqual(text, Text(), what);
        }

        [TestMethod]
        public void TypesWhatIsPressed()
        {
            App.Do(() => MainV2.View.ShowScreen("FlightPlanner"));
            App.Settle();
            var altitude = FlightPlanner.instance.TXT_DefaultAlt;
            App.X("mousemove " + App.Middle(altitude) + " click --repeat 2 --delay 50 1 type 275");
            Reads("275", altitude);
            App.Settle();
            App.Picture("typed.png").Dispose();
            WithBoxes((first, second) =>
            {
                App.X("mousemove " + App.Middle(first) + " click 1 type A@/");
                Reads("A@/", first);
                // a letter that the keyboard has not, xdotool gives to a key for a moment, which can be too short
                App.Run("setxkbmap", "fr");
                // and there @ is AltGr with 0
                App.X("type é@");
                Reads("A@/é@", first);
            });
        }

        [TestMethod]
        public void ShortcutsAndTheClipboard()
        {
            WithBoxes((first, second) =>
            {
                App.X("mousemove " + App.Middle(first) + " click 1 type --delay 20 heading");
                App.X("key --delay 60 ctrl+a ctrl+c Tab ctrl+v");
                Reads("heading", first);
                Reads("heading", second);
                Assert.AreEqual("heading", App.Run("xclip", "-selection clipboard -o"), "to another program");
                App.Run("xclip", "-selection clipboard -i", "47.5 °N");
                App.X("key --delay 60 ctrl+a ctrl+v");
                Reads("47.5 °N", second, "from another program");
                App.X("key --delay 60 shift+Left shift+Left Delete");
                Reads("47.5 ", second, "with Shift");
                App.X("key --delay 60 alt+5 alt+f ctrl+minus");
                App.Settle();
                Reads("47.5 ", second, "with Alt and with Ctrl");
            });
        }

        // Inverted, it was not seen on every chip. In the colour of its text it is.
        [TestMethod]
        public void TheTextCursorHasTheColourOfItsText() => WithBoxes((first, second) =>
        {
            App.Do(() =>
            {
                first.ForeColor = Color.Lime;
                first.Focus();
            });
            App.Wait(() =>
            {
                if (!XplatUIMine.TextCursor(out var at, out _))
                    return false;
                using (var picture = App.Picture("text-cursor.png"))
                    return picture.GetPixel(at.X, at.Y + at.Height / 2) == SKColors.Lime;
            }, 10, "it is not seen");
        });

        // Mission Planner is busy while the mouse and the keys are used, so that all of it waits together.
        static void WhileBusy(string input)
        {
            MainV2.instance.BeginInvoke((Action) (() => Thread.Sleep(1000)));
            App.X(input);
            App.Settle();
        }

        [TestMethod]
        public void KeysGoWhereTheClickBeforeThemWent()
        {
            WithBoxes((first, second) =>
            {
                App.X("mousemove " + App.Middle(first) + " click 1 type 1");
                Reads("1", first);
                WhileBusy("mousemove " + App.Middle(second) + " click 1 type 42");
                Reads("42", second);
                Reads("1", first);
            });
        }

        [TestMethod]
        public void AClickThatOpensADialogIsTheLastForThePage()
        {
            WithBoxes((first, second) =>
            {
                var clicked = 0;
                second.MouseDown += (s, e) => clicked++;
                using (var dialog = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(1100, 400) })
                {
                    first.MouseDown += (s, e) => dialog.ShowDialog();
                    WhileBusy("mousemove " + App.Middle(first) + " click 1 mousemove " + App.Middle(second) + " click 1");
                    App.Wait(() => dialog.Visible);
                    App.Settle();
                    App.Do(dialog.Close);
                    Assert.AreEqual(0, clicked);
                }
            });
        }

        [TestMethod]
        public void HeldKeyRepeats()
        {
            WithBoxes((first, second) =>
            {
                App.X("mousemove " + App.Middle(first) + " click 1 type --delay 20 abcdef");
                Reads("abcdef", first);
                App.X("keydown BackSpace sleep 1.5 keyup BackSpace");
                Reads("", first);
            });
        }

        // N is a form, T is one that stays on top, in the order they open. What is seen is what gets the click.
        [DataTestMethod]
        [DataRow("NN", 1)]
        [DataRow("TN", 0)]
        [DataRow("NTN", 1)]
        [DataRow("TTTTTT", 5)]
        public void TheFormThatIsSeenGetsTheClick(string kinds, int seen)
        {
            var clicked = -1;
            Form[] forms = null;
            App.Do(() =>
            {
                forms = kinds.Select((kind, i) => new Form
                {
                    StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(600, 400, 300, 200),
                    TopMost = kind == 'T'
                }).ToArray();
                for (var i = 0; i < forms.Length; i++)
                {
                    var number = i;
                    var page = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(200, 40 * i, 0) };
                    page.MouseDown += (s, e) => clicked = number;
                    forms[i].Controls.Add(page);
                    forms[i].Show();
                }
            });
            try
            {
                App.Settle();
                using (var picture = App.Picture("on-top.png"))
                    Assert.AreEqual(new SKColor(200, (byte) (40 * seen), 0), picture.GetPixel(750, 500));
                App.X("mousemove 750 500 click 1");
                App.Settle();
                Assert.AreEqual(seen, clicked);
            }
            finally
            {
                App.Do(() => Array.ForEach(forms, form => form.Close()));
            }
        }

        [TestMethod]
        public void AnOpenListTakesTheWheel()
        {
            WithBoxes((first, second) =>
            {
                ComboBox list = null;
                NumericUpDown number = null;
                App.Do(() =>
                {
                    list = new ComboBox { Bounds = new Rectangle(20, 5, 200, 20), DropDownStyle = ComboBoxStyle.DropDownList };
                    list.Items.AddRange(Enumerable.Range(0, 100).Select(i => (object) ("number " + i)).ToArray());
                    list.SelectedIndex = 10;
                    number = new NumericUpDown { Bounds = new Rectangle(20, 90, 200, 20), Value = 50 };
                    first.Parent.Controls.AddRange(new Control[] { list, number });
                    first.Hide();
                });
                App.Settle();
                App.X("mousemove " + App.Middle(list) + " click 1");
                App.Settle();
                App.X("mousemove " + App.Middle(number));
                App.Settle();
                using (var before = App.Picture("list.png"))
                {
                    App.X("click 5");
                    App.Settle();
                    using (var after = App.Picture("list-turned.png"))
                        Assert.IsTrue(App.Difference(before, after) > 0.0005, "the list stays");
                }

                Assert.AreEqual((10, 50), App.Ask(() => (list.SelectedIndex, (int) number.Value)));
                App.X("key Escape");
            });
        }

        // At the right edge a submenu opens to the left, over the menu that it belongs to.
        [TestMethod]
        public void ASubmenuLiesOverItsMenu()
        {
            var chosen = "";
            ContextMenuStrip menu = null;
            ToolStripMenuItem[] items = null;
            App.Do(() =>
            {
                items = Enumerable.Range(0, 4).Select(i => new ToolStripMenuItem("entry of level " + i)).ToArray();
                for (var i = 0; i < 4; i++)
                {
                    var item = items[i];
                    item.Click += (s, e) => chosen = item.Text;
                    if (i > 0)
                        items[i - 1].DropDownItems.Add(item);
                }

                menu = new ContextMenuStrip();
                menu.Items.Add(items[0]);
                menu.Show(new Point(1900, 500));
            });
            try
            {
                for (var i = 0; i < 4; i++)
                {
                    App.Settle();
                    var at = App.Ask(() => items[i].Owner.RectangleToScreen(items[i].Bounds));
                    App.X("mousemove " + (at.X + at.Width / 2) + " " + (at.Y + at.Height / 2));
                    Thread.Sleep(500);
                    App.Picture("submenu.png").Dispose();
                    if (i == 3)
                        App.X("click 1");
                }

                App.Settle();
                Assert.AreEqual("entry of level 3", chosen);
            }
            finally
            {
                App.Do(menu.Close);
            }
        }

        // The page of an owner that stays on top lies under what it owns.
        [TestMethod]
        public void AWindowLiesOverItsOwner()
        {
            Form owner = null, owned = null;
            App.Do(() =>
            {
                owner = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(600, 400, 300, 200), TopMost = true };
                owned = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(650, 450, 200, 100), BackColor = Color.Lime };
                owner.Show();
                owned.Show(owner);
            });
            try
            {
                App.Settle();
                using (var picture = App.Picture("owned.png"))
                    Assert.AreEqual(SKColors.Lime, picture.GetPixel(750, 510));
            }
            finally
            {
                App.Do(owned.Close);
                App.Do(owner.Close);
            }
        }

        [TestMethod]
        public void ASecondWindowHasAFrame()
        {
            Form form = null;
            // how much of the page's blue and red texts is seen in the window
            int Page(SKBitmap picture) => Enumerable.Range(0, 400 * 300).Select(i => picture.GetPixel(600 + i % 400, 400 + i / 400))
                .Count(c => c.Blue - c.Red > 90 && c.Red - c.Green > 20 || c.Red - c.Blue > 90);
            using (var picture = App.Picture("second.png"))
                Assert.IsTrue(Page(picture) > 500, "the page has changed: " + Page(picture));
            App.Do(() =>
            {
                form = new Form { Text = "Second window", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(600, 400, 400, 300) };
                form.Show();
            });
            try
            {
                App.Settle();
                using (var picture = App.Picture("second.png"))
                    Assert.AreEqual(0, Page(picture), "the page is seen in the window");

                App.X("mousemove 800 412 mousedown 1 mousemove 850 430 mousemove 900 462 mouseup 1");
                App.Settle();
                Assert.AreEqual(new Point(700, 450), App.Ask(() => form.Location), "moved by its title");
                App.X("mousemove 1087 463 click 1");
                App.Settle();
                Assert.IsTrue(form.IsDisposed, "closed by its button");
            }
            finally
            {
                App.Do(form.Close);
            }
        }

        [TestMethod]
        public void WheelZoomsTheMap()
        {
            var map = FlightData.instance.gMapControl1;
            var before = App.Ask(() => map.Zoom);
            App.X("mousemove " + App.Middle(map) + " click 4");
            App.Settle();
            Assert.IsTrue(App.Ask(() => map.Zoom) > before, "up");
            App.X("click 5");
            App.Settle();
            Assert.AreEqual(before, App.Ask(() => map.Zoom), "down");
        }

        // What is under the mouse stays there.
        [TestMethod]
        public void TheWheelZoomsWhereTheMouseIs()
        {
            App.Do(() => MainV2.View.ShowScreen("FlightPlanner"));
            App.Settle();
            var map = FlightPlanner.instance.MainMap;
            var at = new Point(map.Width / 4, map.Height / 4);
            var (zoom, place, mouse) = App.Ask(() => (map.Zoom, map.FromLocalToLatLng(at.X, at.Y), map.PointToScreen(at)));
            App.X("mousemove " + mouse.X + " " + mouse.Y + " click 4");
            App.Settle();
            Assert.IsTrue(App.Ask(() => map.Zoom) > zoom);
            var now = App.Ask(() => map.FromLatLngToLocal(place));
            Assert.IsTrue(Math.Abs(now.X - at.X) <= 2 && Math.Abs(now.Y - at.Y) <= 2, now + " in place of " + at);
            App.X("click 5");
            App.Settle();
        }

        // It is painted at most nine times a second. With the clock set back by an hour, the last time is ahead.
        [TestMethod]
        public void TheMapIsPaintedWhenTheClockIsSetBack()
        {
            App.Do(() => MainV2.View.ShowScreen("FlightPlanner"));
            App.Settle();
            var map = FlightPlanner.instance.MainMap;
            var paints = 0;
            map.Paint += (sender, e) => paints++;
            App.Do(() =>
            {
                map.Core.lastInvalidation = DateTime.Now.AddHours(1);
                map.Invalidate();
            });
            App.Settle();
            Assert.AreNotEqual(0, paints);
        }

        // What takes long for each place of the mouse leaves some out. It does not run after it, and all else goes on.
        [TestMethod]
        public void AMouseThatIsTooFastLeavesNothingWaiting()
        {
            Form form = null;
            Panel slow = null;
            var other = new System.Windows.Forms.Timer { Interval = 50 };
            int ticks = 0, paints = 0;
            var at = Point.Empty;
            App.Do(() =>
            {
                form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(400, 300), ClientSize = new Size(600, 200) };
                slow = new Panel { Dock = DockStyle.Fill };
                slow.MouseMove += (sender, e) =>
                {
                    at = e.Location;
                    slow.Invalidate();
                    Thread.Sleep(60);
                };
                slow.Paint += (sender, e) => paints++;
                other.Tick += (sender, e) => ticks++;
                form.Controls.Add(slow);
                form.Show();
                other.Start();
            });
            try
            {
                App.Settle();
                var from = App.Ask(() => slow.PointToScreen(new Point(20, 20)));
                App.X($"mousemove {from.X} {from.Y} mousedown 1");
                App.Settle();
                ticks = paints = 0;
                App.X(string.Concat(Enumerable.Range(1, 100).Select(i => $"mousemove {from.X + 5 * i} {from.Y + i} sleep 0.01 ")));
                var (ticked, painted) = (ticks, paints);
                App.Wait(() => at == new Point(520, 120), 1, "it is at " + at);
                Assert.IsTrue(ticked >= 5 && painted >= 5, ticked + " ticks and " + painted + " paints while the mouse moved");
            }
            finally
            {
                App.X("mouseup 1");
                App.Do(other.Dispose);
                App.Do(form.Close);
            }
        }

        [TestMethod]
        public void TheMapGoesWithTheMouse()
        {
            App.Do(() => MainV2.View.ShowScreen("FlightPlanner"));
            App.Settle();
            var map = FlightPlanner.instance.MainMap;
            var (at, place) = App.Ask(() => (map.PointToScreen(new Point(400, 300)), map.FromLocalToLatLng(400, 300)));
            App.X($"mousemove {at.X} {at.Y} mousedown 1 mousemove {at.X + 60} {at.Y + 40} sleep 0.2 mousemove {at.X + 120} {at.Y + 80} sleep 0.2 mouseup 1");
            App.Settle();
            var now = App.Ask(() => map.FromLatLngToLocal(place));
            Assert.IsTrue(Math.Abs(now.X - 520) <= 2 && Math.Abs(now.Y - 380) <= 2, now.ToString());
        }

        [TestMethod]
        public void TheGridOfWaypointsTakesKeys()
        {
            App.Do(() => MainV2.View.ShowScreen("FlightPlanner"));
            App.Settle();
            var grid = FlightPlanner.instance.Commands;
            App.Do(() =>
            {
                foreach (DataGridViewRow row in new[] { grid.Rows[grid.Rows.Add()], grid.Rows[grid.Rows.Add()] })
                {
                    row.Cells["Command"].Value = "WAYPOINT";
                    foreach (var name in new[] { "Param1", "Param2", "Param3", "Param4" })
                        row.Cells[name].Value = "0";
                    row.Cells["Lat"].Value = "47.5";
                    row.Cells["Lon"].Value = "8." + (5 + row.Index);
                    row.Cells["Alt"].Value = "100";
                }
            });
            App.Settle();
            try
            {
                var (at, column) = App.Ask(() =>
                {
                    var altitude = grid.Columns["Alt"].Index;
                    var cell = grid.RectangleToScreen(grid.GetCellDisplayRectangle(altitude, 0, false));
                    return (new Point(cell.X + cell.Width / 2, cell.Y + cell.Height / 2), altitude);
                });
                App.X($"mousemove {at.X} {at.Y} click 1 key --delay 60 ctrl+a type 235");
                App.X("key Return");
                App.Settle();
                App.Picture("waypoints.png").Dispose();
                Assert.AreEqual(("235", "100"), App.Ask(() => (grid[column, 0].Value?.ToString(), grid[column, 1].Value?.ToString())));
                Assert.AreEqual(1, App.Ask(() => Application.OpenForms.Count), "a box is open");
            }
            finally
            {
                App.Do(() => grid.Rows.Clear());
            }
        }

        // The mouse can be beside what it drags.
        [TestMethod]
        public void ADragLeftOfAScrollBarKeepsItsHeight()
        {
            Form form = null;
            VScrollBar bar = null;
            App.Do(() =>
            {
                form = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(600, 300, 300, 500) };
                form.Controls.Add(bar = new VScrollBar { Bounds = new Rectangle(100, 20, 16, 400), Maximum = 1000 });
                form.Show();
            });
            try
            {
                App.Settle();
                var at = App.Ask(() => bar.PointToScreen(new Point(8, 22)));
                App.X($"mousemove {at.X} {at.Y} mousedown 1 mousemove {at.X} {at.Y + 150}");
                App.Settle();
                var value = App.Ask(() => bar.Value);
                Assert.IsTrue(value > 200, value + " beneath");
                App.X($"mousemove {at.X - 60} {at.Y + 150}");
                App.Settle();
                Assert.AreEqual(value, App.Ask(() => bar.Value), "beside");
            }
            finally
            {
                App.X("mouseup 1");
                App.Do(form.Close);
            }
        }

        // On a keyboard with other letters the keys go by their place, as on Windows.
        [TestMethod]
        public void ShortcutsWorkOnARussianKeyboard()
        {
            WithBoxes((first, second) =>
            {
                App.X("mousemove " + App.Middle(first) + " click 1 type --delay 20 heading");
                Reads("heading", first);
                App.Run("setxkbmap", "ru");
                // the keys that have A, C and V elsewhere
                App.X("key --delay 60 ctrl+38 ctrl+54 Tab ctrl+55");
                Reads("heading", second);
            });
        }

        // The menu is made anew with each page that is chosen.
        [TestMethod]
        public void TheMenuOfPagesLeavesNoWindows()
        {
            App.Do(() => MainV2.View.ShowScreen("SWConfig"));
            var menu = App.Ask(() => StartupHook.Find(MainV2.View.current.Control));
            int Windows(int times)
            {
                for (var i = 0; i < times; i++)
                    App.Do(() => menu.DrawMenu(menu.Pages.OfType<BackstageViewPage>().First(), true));
                App.Settle();
                lock (Hwnd.windows)
                    return Hwnd.windows.Count;
            }

            var once = Windows(1);
            Assert.AreEqual(once, Windows(5));
        }

        // The one that is clicked or called comes to the front, with what it owns. The main form stays behind them,
        // since it would hide them all.
        [TestMethod]
        public void AWindowComesToTheFront()
        {
            Form first = null, second = null, owned = null;
            App.Do(() =>
            {
                Form At(int x, int y, int width, int height, Color color) => new Form
                    { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(x, y, width, height), BackColor = color };
                first = At(600, 400, 300, 200, Color.Lime);
                second = At(700, 450, 300, 200, Color.Red);
                owned = At(780, 500, 100, 80, Color.Blue);
                first.Show();
                owned.Show(first);
                second.Show();
            });
            (SKColor, SKColor) Seen()
            {
                App.Settle();
                using (var picture = App.Picture("front.png"))
                    return (picture.GetPixel(750, 500), picture.GetPixel(830, 550));
            }

            try
            {
                Assert.AreEqual((SKColors.Red, SKColors.Red), Seen(), "as they opened");
                App.X("mousemove 650 500 click 1");
                Assert.AreEqual((SKColors.Lime, SKColors.Blue), Seen(), "clicked");
                App.Do(second.BringToFront);
                Assert.AreEqual((SKColors.Red, SKColors.Red), Seen(), "brought to the front");
                App.Do(first.Activate);
                Assert.AreEqual((SKColors.Lime, SKColors.Blue), Seen(), "activated");
                App.X("mousemove 1600 900 click 1");
                Assert.AreEqual((SKColors.Lime, SKColors.Blue), Seen(), "the page is clicked");
                App.Do(() => MainV2.instance.TopMost = true);
                Assert.AreEqual((SKColors.Lime, SKColors.Blue), Seen(), "with the main form in full screen");
            }
            finally
            {
                App.Do(() =>
                {
                    MainV2.instance.TopMost = false;
                    second.Close();
                    first.Close();
                });
            }
        }

        // The owner of a dialog comes to the front when that closes, and what it owns comes with it.
        [TestMethod]
        public void ADialogLiesOverWhatWaitsForIt()
        {
            Form owned = null, dialog = null, box = null;
            App.Do(() =>
            {
                Form At(int x, int y, Color color) => new Form
                    { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(x, y, 300, 200), BackColor = color };
                owned = At(600, 400, Color.Red);
                dialog = At(650, 430, Color.Lime);
                box = At(1100, 400, Color.Blue);
                owned.Show(MainV2.instance);
            });
            SKColor Seen()
            {
                App.Settle();
                using (var picture = App.Picture("dialog-over.png"))
                    return picture.GetPixel(750, 540);
            }

            try
            {
                MainV2.instance.BeginInvoke((Action) (() => dialog.ShowDialog()));
                App.Wait(() => dialog.Visible);
                Assert.AreEqual(SKColors.Lime, Seen());
                MainV2.instance.BeginInvoke((Action) (() => box.ShowDialog(MainV2.instance)));
                App.Wait(() => box.Visible);
                App.Do(box.Close);
                Assert.AreEqual(SKColors.Lime, Seen(), "after a box of the main form");
            }
            finally
            {
                App.Do(() =>
                {
                    dialog.Close();
                    owned.Close();
                });
            }
        }

        // It is written in a character set of Windows.
        [TestMethod]
        public void HelpHasItsText()
        {
            App.Do(() => MainV2.View.ShowScreen("Help"));
            App.Settle();
            StringAssert.Contains(App.Ask(() => MainV2.View.current.Control.Controls.Find("richTextBox1", true).First().Text), "Mission Planner");
        }

        // The page before it stays on the screen until the next one is drawn.
        [TestMethod]
        public void APageThatOpensIsNeverEmpty()
        {
            var names = new[] { "FlightPlanner", "Simulation", "FlightData", "FlightPlanner", "FlightData", "Simulation", "FlightData" };
            var changed = 0;
            var watch = System.Threading.Tasks.Task.Run(() => Desktop.Watch(540, 1920, () => Volatile.Read(ref changed) == names.Length));
            foreach (var name in names)
            {
                App.Do(() => MainV2.View.ShowScreen(name));
                App.Settle();
                changed++;
            }

            var (read, empty) = watch.Result;
            Assert.IsTrue(read > 500, read + " looks are too few");
            Assert.AreEqual(0, empty, "of " + read);
        }

        // A page that is not done after two seconds is seen as it is.
        [TestMethod]
        public void APageThatTakesLongIsSeen()
        {
            var end = false;
            var page = new Panel { Bounds = new Rectangle(0, 100, 1920, 900), BackColor = Color.Lime };
            var opens = System.Diagnostics.Stopwatch.StartNew();
            MainV2.instance.BeginInvoke((Action) (() =>
            {
                var label = new Label { Size = new Size(100, 20), BackColor = Color.Lime };
                page.Controls.Add(label);
                MainV2.instance.Controls.Add(page);
                page.BringToFront();
                page.Refresh();
                // no frame is drawn without a change meanwhile
                while (!Volatile.Read(ref end))
                    label.Visible = !label.Visible;

                page.Dispose();
            }));
            try
            {
                SpinWait.SpinUntil(() =>
                {
                    Thread.Sleep(50);
                    using (var picture = App.Picture("long-page.png"))
                        return picture.GetPixel(960, 800) == SKColors.Lime;
                }, 8000);
                Assert.IsTrue(opens.ElapsedMilliseconds < 4000, opens.ElapsedMilliseconds + " ms");
            }
            finally
            {
                Volatile.Write(ref end, true);
                App.Settle();
            }
        }

        [TestMethod]
        public void TheLineOfADraggedSplitterIsSeen()
        {
            App.Do(() => MainV2.View.ShowScreen("FlightData"));
            App.Settle();
            var split = App.Ask(() => (SplitContainer) FlightData.instance.Controls.Find("MainH", true)[0]);
            var from = App.Ask(() => split.PointToScreen(new Point(split.SplitterDistance + split.SplitterWidth / 2, 600)));
            SKColor[] Around(SKBitmap picture) => Enumerable.Range(from.X + 90, 20).Select(x => picture.GetPixel(x, from.Y + 100)).ToArray();
            using (var before = App.Picture("splitter.png"))
            {
                App.X($"mousemove {from.X} {from.Y} mousedown 1 mousemove {from.X + 50} {from.Y}");
                App.Settle();
                App.X($"mousemove {from.X + 100} {from.Y}");
                App.Settle();
                try
                {
                    using (var during = App.Picture("splitter-dragged.png"))
                        CollectionAssert.IsSubsetOf(new[] { SKColors.Black, SKColors.White }, Around(during), "no line");
                }
                finally
                {
                    App.X($"mousemove {from.X} {from.Y} mouseup 1");
                }

                App.Settle();
                using (var after = App.Picture("splitter-let-go.png"))
                    CollectionAssert.AreEqual(Around(before), Around(after), "the line stays");
            }
        }

        [TestMethod]
        public void SmallAndBack()
        {
            App.Do(() => MainV2.View.ShowScreen("FlightPlanner"));
            App.Settle();
            using (var before = App.Picture("before.png"))
            {
                foreach (var size in new[] { "1 1", "300 200", "1920 1080" })
                {
                    App.X("windowsize " + App.Window + " " + size);
                    App.Settle();
                }

                Thread.Sleep(500);
                using (var after = App.Picture("small-and-back.png"))
                    Assert.IsTrue(App.Difference(before, after) < 0.01, App.Difference(before, after) + " differs");
            }
        }

        [TestMethod]
        public void ABusyPageDoesNotStopTheWindow()
        {
            var hud = FlightData.myhud;
            FlightData.hudGStreamer.Start("videotestsrc is-live=true ! video/x-raw,format=BGRA,width=960,height=540,framerate=30/1 ! appsink name=outsink sync=true");
            try
            {
                App.Wait(() => hud.VideoPictures > 10, 20, "no video");
                var ends = DateTime.MaxValue;
                MainV2.instance.BeginInvoke((Action) (() =>
                {
                    Thread.Sleep(3000);
                    ends = DateTime.Now;
                }));
                Thread.Sleep(300);
                App.X("windowsize " + App.Window + " 1500 900");
                Thread.Sleep(700);
                using (var busy = App.Picture("busy.png"))
                {
                    Assert.AreEqual(DateTime.MaxValue, ends, "it was not busy any more");
                    Assert.AreNotEqual(SKColors.Black, busy.GetPixel(1200, 700), "inside the window");
                    Assert.AreEqual(SKColors.Black, busy.GetPixel(1700, 1000), "outside it");
                }

                App.Wait(() => ends != DateTime.MaxValue);
                var pictures = hud.VideoPictures;
                App.Wait(() => hud.VideoPictures > pictures + 2);
                Assert.IsTrue(DateTime.Now - ends < TimeSpan.FromSeconds(0.5), (DateTime.Now - ends).ToString());
            }
            finally
            {
                FlightData.hudGStreamer.Stop();
                App.X("windowsize " + App.Window + " 1920 1080");
                App.Settle();
            }
        }

        // Until the first packet comes, the wait is where the pipeline will listen itself.
        [DataTestMethod]
        [DataRow("address=127.0.0.1 port=5691", "udp 127.0.0.1:5691")]
        [DataRow("port=5692 address=\"localhost\"", "udp 127.0.0.1:5692")]
        [DataRow("port=5693", "udp 0.0.0.0:5693")]
        [DataRow("address=0.0.0.0 port=5694", "udp 0.0.0.0:5694")]
        [DataRow("address=::1 port=5695", "udp6 [::1]:5695")]
        public void TheWaitForAVideoIsWhereItsPipelineListens(string source, string address)
        {
            var port = int.Parse(address.Split(':').Last());
            AutoConnect.ProcessEntry(new AutoConnect.ConnectionInfo("test", true, port, AutoConnect.ProtocolType.Udp,
                AutoConnect.ConnectionFormat.Video, AutoConnect.Direction.Inbound, "udpsrc " + source + " ! fakesink name=address=10.0.0.1"));
            Assert.AreEqual(address, Running.Listens(Environment.ProcessId).Single(a => a.EndsWith(":" + port)));
        }

        // As a camera's does: its packets come to a port of AutoConnect's list, and that starts the video.
        [TestMethod]
        public void AStreamThatArrivesIsShown()
        {
            var stream = new AutoConnect.ConnectionInfo("test", true, 5699, AutoConnect.ProtocolType.Udp, AutoConnect.ConnectionFormat.Video,
                AutoConnect.Direction.Inbound, "udpsrc address=127.0.0.1 port=5699 ! application/x-rtp,encoding-name=JPEG,payload=26 ! " +
                "rtpjpegdepay ! jpegdec ! videoconvert ! video/x-raw,format=BGRA ! appsink name=outsink sync=false");
            AutoConnect.connectionInfos.Add(stream);
            AutoConnect.ProcessEntry(stream);
            var camera = new GStreamer();
            camera.Start("videotestsrc is-live=true ! video/x-raw,format=I420,width=320,height=240,framerate=30/1 ! tee name=two ! queue ! " +
                         "jpegenc ! rtpjpegpay ! udpsink host=127.0.0.1 port=5699 two. ! queue ! videoconvert ! " +
                         "video/x-raw,format=BGRA ! appsink name=outsink sync=false");
            try
            {
                var pictures = FlightData.myhud.VideoPictures;
                App.Wait(() => FlightData.myhud.VideoPictures > pictures + 10, 20, "no video");
            }
            finally
            {
                AutoConnect.connectionInfos.Remove(stream);
                FlightData.hudGStreamer.Stop();
                camera.Stop();
            }
        }
    }
}
