using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    // A Form that runs on a thread of its own, as a program's does.
    sealed class FormsThread : IDisposable
    {
        // What a control threw. Without a handler the forms ask in a box, which nobody answers.
        static Exception thrown;
        readonly Form form;
        readonly Thread thread;

        static FormsThread() => Application.ThreadException += (s, e) => thrown = e.Exception;

        FormsThread(Form form)
        {
            this.form = form;
            var shown = new ManualResetEventSlim();
            form.Shown += (s, e) => shown.Set();
            thread = new Thread(() => Application.Run(form)) { IsBackground = true };
            thread.Start();
            Assert.IsTrue(shown.Wait(10000), "the form was not shown");
        }

        public static FormsThread Run(Form form) => new FormsThread(form);

        public T Ask<T>(Func<T> question) => (T) form.Invoke(question);

        public bool Ends(int milliseconds) => thread.Join(milliseconds);

        public void Dispose()
        {
            // The form can close when no dialog is open. A test that failed can have left one.
            for (var time = Stopwatch.StartNew(); !thread.Join(20) && time.ElapsedMilliseconds < 10000;)
                if (form.IsHandleCreated)
                    form.BeginInvoke((Action) (() => (Application.OpenForms.Cast<Form>().LastOrDefault(f => f.Modal) ?? form).Close()));
            Assert.IsFalse(thread.IsAlive, "the form did not close");
            if (Interlocked.Exchange(ref thrown, null) is { } e)
                throw new AssertFailedException("a control threw", e);
        }
    }

    [TestClass]
    public class FormsTests
    {
        sealed class Counter : Control
        {
            int paints;

            public int Paints => Volatile.Read(ref paints);

            protected override void OnPaint(PaintEventArgs e) => Interlocked.Increment(ref paints);
        }

        [TestMethod]
        public void RepaintFromAnotherThreadIsNeverLost()
        {
            var control = new Counter { Size = new Size(100, 100) };
            var form = new Form();
            form.Controls.Add(control);
            using (FormsThread.Run(form))
            {
                Pester(control.Invalidate);
                var count = control.Paints;
                control.Invalidate();
                Assert.IsTrue(SpinWait.SpinUntil(() => control.Paints > count, 1000),
                    "no paint after " + count);
            }
        }

        // Asks for its next paint in each paint.
        sealed class Restless : Panel
        {
            protected override void OnPaint(PaintEventArgs e) => Invalidate();
        }

        [TestMethod]
        public void TheQueueHoldsAWindowOnce()
        {
            var control = new Restless { BorderStyle = BorderStyle.FixedSingle };
            var form = new Form();
            form.Controls.Add(control);
            using (var forms = FormsThread.Run(form))
            {
                // now its border waits for a paint too
                forms.Ask(() => control.Width++);
                Thread.Sleep(1000);
                var waiting = Hwnd.ObjectFromHandle(forms.Ask(() => control.Handle)).Queue.Paint.Count;
                Assert.IsTrue(waiting <= 2, waiting + " paints wait for two windows");
            }
        }

        [TestMethod]
        public void OneWindowDoesNotHoldUpTheOthers()
        {
            var control = new Restless { BorderStyle = BorderStyle.FixedSingle };
            var other = new Counter { Top = 200 };
            var form = new Form();
            form.Controls.AddRange(new Control[] { control, other });
            using (var forms = FormsThread.Run(form))
            {
                var count = forms.Ask(() =>
                {
                    control.Width++;
                    other.Invalidate();
                    return other.Paints;
                });
                Assert.IsTrue(SpinWait.SpinUntil(() => other.Paints > count, 1000));
            }
        }

        // A window that closes loses its parent, while the host's thread asks where it is for a frame.
        [TestMethod]
        public void AWindowCanLoseItsParentMeanwhile()
        {
            var control = new Control();
            var form = new Form();
            form.Controls.Add(control);
            using (var forms = FormsThread.Run(form))
            {
                var window = Hwnd.ObjectFromHandle(forms.Ask(() => control.Handle));
                var parent = window.parent;
                var end = false;
                var other = new Thread(() =>
                {
                    while (!Volatile.Read(ref end))
                    {
                        Volatile.Write(ref window.parent, null);
                        Volatile.Write(ref window.parent, parent);
                    }
                });
                other.Start();
                try
                {
                    for (var time = Stopwatch.StartNew(); time.ElapsedMilliseconds < 1000;)
                    {
                        int x = 0, y = 0;
                        XplatUI.driver.ClientToScreen(window.Handle, ref x, ref y);
                        Assert.IsTrue(window.Mapped && window.Enabled);
                    }
                }
                finally
                {
                    Volatile.Write(ref end, true);
                    other.Join();
                }
            }
        }

        // As a host gives what the mouse does, in the window's own pixels.
        static void Mouse(FormsThread forms, Msg message, Control to, int x = 5, int y = 5, int buttons = 0)
        {
            forms.Ask(() =>
            {
                var at = to.PointToScreen(new Point(x, y));
                XplatUI.driver.SendMessage(IntPtr.Zero, message, (IntPtr) buttons, (IntPtr) (at.Y << 16 | at.X));
                Application.DoEvents();
                return 0;
            });
        }

        static void MoveMouse(FormsThread forms, Control to, int x = 5, int y = 5) =>
            Mouse(forms, Msg.WM_MOUSEMOVE, to, x, y);

        static void Click(FormsThread forms, Control to)
        {
            MoveMouse(forms, to);
            Mouse(forms, Msg.WM_LBUTTONDOWN, to, buttons: 1);
            Mouse(forms, Msg.WM_LBUTTONUP, to);
        }

        [TestMethod]
        public void AControlKnowsThatTheMouseHasLeft()
        {
            int entered = 0, left = 0;
            var control = new Label();
            control.MouseEnter += (s, e) => entered++;
            control.MouseLeave += (s, e) => left++;
            var form = new Form { ClientSize = new Size(300, 300) };
            form.Controls.Add(control);
            using (var forms = FormsThread.Run(form))
            {
                MoveMouse(forms, control);
                MoveMouse(forms, form, 200, 200);
                Assert.AreEqual((1, 1), (entered, left), "over the bare form");
                MoveMouse(forms, control);
                Assert.AreEqual((2, 1), (entered, left), "back again");
            }
        }

        [TestMethod]
        public void AClickDoesNotReachThePageBehindADialog()
        {
            var button = new Button();
            var clicks = 0;
            button.Click += (s, e) => clicks++;
            var form = new Form { ClientSize = new Size(800, 600) };
            form.Controls.Add(button);
            using (var forms = FormsThread.Run(form))
            {
                Click(forms, button);
                Assert.AreEqual(1, clicks);
                var inside = new Button();
                var closed = 0;
                inside.Click += (s, e) => closed++;
                var dialog = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(400, 300), ClientSize = new Size(200, 100) };
                dialog.Controls.Add(inside);
                form.BeginInvoke((Action) (() => dialog.ShowDialog()));
                Assert.IsTrue(SpinWait.SpinUntil(() => forms.Ask(() => dialog.Visible), 2000));
                Click(forms, button);
                Assert.AreEqual(1, clicks, "behind the dialog");
                Click(forms, inside);
                Assert.AreEqual(1, closed, "in the dialog");
                forms.Ask(() =>
                {
                    dialog.Close();
                    return 0;
                });
                Assert.IsTrue(SpinWait.SpinUntil(() => !dialog.Modal, 2000));
                Click(forms, button);
                Assert.AreEqual(2, clicks, "after the dialog");
            }
        }

        // The keys come faster than the forms take them. Each letter has the keys that were held with it.
        [TestMethod]
        public void KeysAreHeldAsTheMessagesSay()
        {
            var seen = new List<Keys>();
            var box = new TextBox();
            box.KeyDown += (s, e) => seen.Add(e.KeyData);
            var form = new Form();
            form.Controls.Add(box);
            using (var forms = FormsThread.Run(form))
            {
                forms.Ask(() =>
                {
                    box.Focus();
                    void Key(Msg message, Keys key) =>
                        XplatUI.driver.PostMessage(box.Handle, message, (IntPtr) (int) key, IntPtr.Zero);
                    Key(Msg.WM_KEYDOWN, Keys.ControlKey);
                    Key(Msg.WM_KEYDOWN, Keys.F);
                    Key(Msg.WM_KEYUP, Keys.F);
                    Key(Msg.WM_KEYUP, Keys.ControlKey);
                    Key(Msg.WM_KEYDOWN, Keys.ShiftKey);
                    Key(Msg.WM_KEYDOWN, Keys.Left);
                    Key(Msg.WM_KEYUP, Keys.ShiftKey);
                    Key(Msg.WM_KEYDOWN, Keys.G);
                    return 0;
                });
                forms.Ask(() =>
                {
                    Application.DoEvents();
                    return 0;
                });
                CollectionAssert.AreEqual(new[]
                {
                    Keys.Control | Keys.ControlKey, Keys.Control | Keys.F, Keys.Shift | Keys.ShiftKey,
                    Keys.Shift | Keys.Left, Keys.G
                }, seen, string.Join("; ", seen));
            }
        }

        // Enter and Tab are text only where a control takes them as text.
        [TestMethod]
        public void AKeyThatWasUsedIsNotTyped()
        {
            var notes = new TextBox { Multiline = true, AcceptsReturn = true, Height = 80 };
            TextBox first = new TextBox { Top = 100, Text = "ab" }, second = new TextBox { Top = 130 };
            var button = new Button { Top = 160 };
            var clicks = 0;
            button.Click += (s, e) => clicks++;
            var form = new Form { AcceptButton = button };
            form.Controls.AddRange(new Control[] { notes, first, second, button });
            using (var forms = FormsThread.Run(form))
            {
                void Press(Control to, Keys key)
                {
                    forms.Ask(() =>
                    {
                        to.Focus();
                        XplatUI.driver.PostMessage(to.Handle, Msg.WM_KEYDOWN, (IntPtr) (int) key, IntPtr.Zero);
                        XplatUI.driver.PostMessage(to.Handle, Msg.WM_KEYUP, (IntPtr) (int) key, IntPtr.Zero);
                        return 0;
                    });
                    Thread.Sleep(100);
                }

                Press(notes, Keys.Return);
                Assert.AreEqual(Environment.NewLine, forms.Ask(() => notes.Text));
                forms.Ask(() => first.SelectionStart = 2);
                Press(first, Keys.Back);
                Assert.AreEqual("a", forms.Ask(() => first.Text));
                Press(first, Keys.Return);
                Assert.AreEqual(("a", 1), (forms.Ask(() => first.Text), clicks));
                Press(first, Keys.Tab);
                Assert.AreEqual(("a", "", true), forms.Ask(() => (first.Text, second.Text, second.Focused)));
            }
        }

        [TestMethod]
        public void TheWheelIsForWhatIsUnderTheMouse()
        {
            Control turned = null;
            var behind = new Panel { Size = new Size(300, 300) };
            var form = new Form { ClientSize = new Size(600, 600) };
            form.Controls.Add(behind);
            var inside = new Panel { Size = new Size(100, 100) };
            var second = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(50, 50), ClientSize = new Size(100, 100) };
            second.Controls.Add(inside);
            foreach (var panel in new[] { behind, inside })
                panel.MouseWheel += (s, e) => turned = (Control) s;
            using (var forms = FormsThread.Run(form))
            {
                MoveMouse(forms, behind, 250, 250);
                Mouse(forms, Msg.WM_MOUSEWHEEL, behind, 250, 250, 120 << 16);
                Assert.AreSame(behind, turned);
                forms.Ask(() =>
                {
                    second.Show();
                    return 0;
                });
                MoveMouse(forms, inside, 50, 50);
                Mouse(forms, Msg.WM_MOUSEWHEEL, inside, 50, 50, 120 << 16);
                Assert.AreSame(inside, turned, "in a window on top");
                forms.Ask(() =>
                {
                    second.Close();
                    return 0;
                });
            }
        }

        // A page with settings is scrolled with the mouse over them.
        [TestMethod]
        public void TheWheelTurnsOnlyAValueThatHasTheFocus()
        {
            var page = new Panel { Size = new Size(300, 300), AutoScroll = true };
            var list = new ComboBox { Bounds = new Rectangle(10, 100, 100, 20), DropDownStyle = ComboBoxStyle.DropDownList };
            list.Items.AddRange(new object[] { "a", "b", "c" });
            list.SelectedIndex = 1;
            var number = new NumericUpDown { Bounds = new Rectangle(10, 100, 100, 20), Value = 50, Visible = false };
            var off = new NumericUpDown { Bounds = new Rectangle(10, 100, 100, 20), Value = 50, Enabled = false, Visible = false };
            var slider = new TrackBar { Bounds = new Rectangle(10, 100, 100, 20), Maximum = 10, Value = 5, Visible = false };
            var other = new TextBox { Location = new Point(10, 2000) };
            page.Controls.AddRange(new Control[] { list, number, off, slider, other });
            var form = new Form { ClientSize = new Size(600, 600) };
            form.Controls.Add(page);
            using (var forms = FormsThread.Run(form))
            {
                int Turn(Control over)
                {
                    forms.Ask(() =>
                    {
                        foreach (Control control in page.Controls)
                            control.Visible = control == over || control == other;
                        page.AutoScrollPosition = Point.Empty;
                        return 0;
                    });
                    MoveMouse(forms, over, 20, 10);
                    Mouse(forms, Msg.WM_MOUSEWHEEL, over, 20, 10, -120 << 16);
                    return forms.Ask(() => -page.AutoScrollPosition.Y);
                }

                forms.Ask(() => other.Focus());
                foreach (var control in new Control[] { list, number, off, slider })
                    Assert.IsTrue(Turn(control) > 0, "the page stays, over " + control.GetType().Name);
                Assert.AreEqual((1, 50, 50, 5), forms.Ask(() => (list.SelectedIndex, (int) number.Value, (int) off.Value, slider.Value)));
                forms.Ask(() =>
                {
                    page.AutoScrollPosition = Point.Empty;
                    list.Visible = number.Visible = slider.Visible = true;
                    list.Location = new Point(10, 20);
                    slider.Location = new Point(10, 50);
                    return 0;
                });
                foreach (var control in new Control[] { list, number, slider })
                {
                    forms.Ask(() => control.Focus());
                    MoveMouse(forms, control, 20, 10);
                    Mouse(forms, Msg.WM_MOUSEWHEEL, control, 20, 10, -120 << 16);
                }

                Assert.AreEqual((2, 49, 6), forms.Ask(() => (list.SelectedIndex, (int) number.Value, slider.Value)), "with the focus");
                Assert.AreEqual(0, forms.Ask(() => page.AutoScrollPosition.Y), "the page is scrolled too");
                forms.Ask(() => number.Focus());
                MoveMouse(forms, number, 92, 5);
                Mouse(forms, Msg.WM_MOUSEWHEEL, number, 92, 5, -120 << 16);
                Assert.AreEqual(48, forms.Ask(() => (int) number.Value), "over its arrows");
            }
        }

        // As RangeControl does with the slider of a parameter.
        [TestMethod]
        public void AHandlerCanKeepAValueFromTheWheel()
        {
            var number = new NumericUpDown { Value = 50 };
            var slider = new TrackBar { Location = new Point(0, 50), Maximum = 10, Value = 5 };
            var calls = 0;
            var form = new Form { ClientSize = new Size(600, 600) };
            foreach (var control in new Control[] { number, slider })
            {
                control.MouseWheel += (s, e) =>
                {
                    ((HandledMouseEventArgs) e).Handled = true;
                    calls++;
                };
                form.Controls.Add(control);
            }

            using (var forms = FormsThread.Run(form))
            {
                foreach (var control in new Control[] { number, slider })
                {
                    forms.Ask(() => control.Focus());
                    MoveMouse(forms, control, 20, 10);
                    Mouse(forms, Msg.WM_MOUSEWHEEL, control, 20, 10, -120 << 16);
                }

                Assert.AreEqual((50, 5, 2), forms.Ask(() => ((int) number.Value, slider.Value, calls)));
            }
        }

        [TestMethod]
        public void TheProgramEndsWhenItsFormClosesInsideADialog()
        {
            var main = new Form();
            using (var forms = FormsThread.Run(main))
            {
                main.BeginInvoke((Action) (() =>
                {
                    using (var dialog = new Form())
                    {
                        dialog.Shown += (s, e) =>
                        {
                            dialog.Close();
                            main.Close();
                        };
                        dialog.ShowDialog();
                    }
                }));
                Assert.IsTrue(forms.Ends(5000), "its loop goes on without a form");
            }
        }

        [TestMethod]
        public void AStatusCanCloseAtAnyTime()
        {
            using (var forms = FormsThread.Run(new Form()))
            {
                for (var i = 0; i < 100; i++)
                    forms.Ask(() =>
                    {
                        new MissionPlanner.Controls.Status().Dispose();
                        return 0;
                    });
                // what it does by time, it does not do to a closed control: that would end the whole process
                Thread.Sleep(200);
                Assert.IsFalse(forms.Ask(() => new MissionPlanner.Controls.Status().Visible), "it shows from the start");
            }
        }

        // The phones have a list's entries and the scroll bars as wide as a finger.
        [TestMethod]
        public void SizesAreForAMouse()
        {
            using (var list = new ComboBox { Font = new Font("Liberation Sans", 8.25f) })
                Assert.IsTrue(list.ItemHeight < 20, list.ItemHeight + " for an entry");
            Assert.AreEqual((16, 16), (SystemInformation.VerticalScrollBarWidth, SystemInformation.HorizontalScrollBarHeight));
        }

        // .NET gives no path for a folder that is not there, and a new user has neither Desktop nor Documents.
        [DataTestMethod]
        [DataRow(typeof(OpenFileDialog))]
        [DataRow(typeof(SaveFileDialog))]
        [DataRow(typeof(FolderBrowserDialog))]
        public void AFileDialogOpens(Type type)
        {
            Environment.SetEnvironmentVariable("HOME", App.NewHome());
            Assert.AreEqual("", Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
            if (Directory.Exists(".mono"))
                Directory.Delete(".mono", true);
            var form = new Form();
            using (var forms = FormsThread.Run(form))
            {
                Show((CommonDialog) Activator.CreateInstance(type), form, forms);
                Assert.AreEqual(2, forms.Ask(() => Application.OpenForms.Count));
            }

            // what the dialogs remember is the user's
            Assert.IsFalse(Directory.Exists(".mono"));
        }

        // The dialog's window, once it is there.
        static Form Show(CommonDialog dialog, Form form, FormsThread forms)
        {
            Exception thrown = null;
            form.BeginInvoke((Action) (() =>
            {
                try
                {
                    dialog.ShowDialog();
                }
                catch (Exception e)
                {
                    thrown = e;
                }
            }));
            Form shown = null;
            SpinWait.SpinUntil(() => thrown != null || (shown = forms.Ask(() =>
                Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Modal && f.Visible))) != null, 5000);
            Assert.IsNull(thrown, thrown?.ToString());
            Assert.IsNotNull(shown, "no dialog");
            return shown;
        }

        // A file dialog makes small pictures of a folder's pictures on a thread of its own.
        static OpenFileDialog Pictures(int count)
        {
            var folder = Path.Combine(App.NewHome(), "Pictures");
            Directory.CreateDirectory(folder);
            using (var bitmap = new SKBitmap(100, 100))
            using (var data = bitmap.Encode(SKEncodedImageFormat.Png, 100))
                for (var i = 0; i < count; i++)
                    File.WriteAllBytes(Path.Combine(folder, i + ".png"), data.ToArray());
            return new OpenFileDialog { InitialDirectory = folder };
        }

        [TestMethod]
        public void AFileDialogClosesWhileItMakesItsPictures()
        {
            for (var i = 0; i < 10; i++)
            {
                var form = new Form();
                using (var forms = FormsThread.Run(form))
                    Show(Pictures(200), form, forms);
            }
        }

        [TestMethod]
        public void AFileDialogHasThePicturesOfItsLastFolder()
        {
            object Of(object owner, string property) => owner.GetType()
                .GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(owner);
            int Made(IEnumerable<object> entries) => entries.Count(entry => Of(entry, "Image") != null);
            var form = new Form();
            using (var forms = FormsThread.Run(form))
            {
                var dialog = Pictures(50);
                var folders = new[] { Pictures(30).InitialDirectory, dialog.InitialDirectory };
                var files = Show(dialog, form, forms).Controls.OfType<ListView>().Single();
                object[] Entries() => files.Items.Cast<object>().Select(item => Of(item, "FSEntry")).ToArray();
                var change = files.GetType().GetMethod("ChangeDirectory", new[] { typeof(object), typeof(string) });
                var left = new List<object>();
                for (var i = 0; i < 40; i++)
                {
                    // some go on before the folder's list is there
                    if (i % 3 > 0)
                        SpinWait.SpinUntil(() => forms.Ask(() => files.Items.Count) > 0, 1000);
                    left.AddRange(forms.Ask(Entries));
                    forms.Ask(() => change.Invoke(files, new object[] { null, folders[i % 2] }));
                }

                Assert.IsTrue(SpinWait.SpinUntil(() => forms.Ask(() => Made(Entries())) == 50, 5000), forms.Ask(() => Made(Entries())) + " of 50 pictures");
                Assert.IsTrue(left.Count > 500, left.Count + " files");
                Assert.AreEqual(0, forms.Ask(() => Made(left)), "pictures of files that were left");
            }
        }

        // A dialog that closes activates the one under it, which can be gone.
        [TestMethod]
        public void AFormThatIsGoneIsNotActivated()
        {
            using (var forms = FormsThread.Run(new Form()))
                forms.Ask(() =>
                {
                    var form = new Form();
                    form.Show();
                    var handle = form.Handle;
                    form.Dispose();
                    XplatUI.driver.Activate(handle);
                    return 0;
                });
        }

        [TestMethod]
        public void TheHostCanListTheForms()
        {
            using (var forms = FormsThread.Run(new Form()))
            {
                var end = false;
                var listing = Task.Run(() =>
                {
                    while (!Volatile.Read(ref end))
                        lock (((ICollection) Application.OpenForms).SyncRoot)
                            Application.OpenForms.Cast<Form>().ToArray();
                });
                for (var i = 0; i < 300 && !listing.IsCompleted; i++)
                    forms.Ask(() =>
                    {
                        var form = new Form();
                        form.Show();
                        form.Close();
                        return 0;
                    });
                Volatile.Write(ref end, true);
                listing.Wait();
            }
        }

        [TestMethod]
        public void TheHostIsWokenOnceForAFrame()
        {
            var woken = 0;
            XplatUIMine.PaintAsked = () => Interlocked.Increment(ref woken);
            try
            {
                var control = new Counter { Size = new Size(10, 10) };
                var form = new Form();
                form.Controls.Add(control);
                using (var forms = FormsThread.Run(form))
                {
                    forms.Ask(() => 0);
                    Thread.Sleep(100);
                    XplatUIMine.PaintPending = false;
                    woken = 0;
                    forms.Ask(() =>
                    {
                        control.Refresh();
                        control.Refresh();
                        return 0;
                    });
                    Assert.AreEqual(1, woken);
                }
            }
            finally
            {
                XplatUIMine.PaintAsked = null;
            }
        }


        [TestMethod]
        public void PointerFollowsTheControl()
        {
            var box = new TextBox();
            var label = new Label { Top = 50, Cursor = Cursors.Hand };
            var plain = new Label { Top = 100 };
            var form = new Form();
            form.Controls.AddRange(new Control[] { box, label, plain });
            using (var forms = FormsThread.Run(form))
            {
                MoveMouse(forms, box);
                Assert.AreEqual(StdCursor.IBeam, XplatUIMine.Pointer, "a text box");
                MoveMouse(forms, label);
                Assert.AreEqual(StdCursor.Hand, XplatUIMine.Pointer, "a label with a pointer of its own");
                MoveMouse(forms, plain);
                Assert.AreEqual(StdCursor.Default, XplatUIMine.Pointer, "a plain label");
                MoveMouse(forms, box);
                MoveMouse(forms, form, 200, 200);
                Assert.AreEqual(StdCursor.Default, XplatUIMine.Pointer, "the form");
            }
        }

        [TestMethod]
        public void AControlElsewhereDoesNotChangeThePointer()
        {
            // not at the upper left, neither in the form nor on the screen
            var box = new TextBox { Left = 150 };
            var button = new Button { Top = 50 };
            var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(250, 250) };
            form.Controls.AddRange(new Control[] { box, button });
            using (var forms = FormsThread.Run(form))
            {
                StdCursor After(Action action) => forms.Ask(() =>
                {
                    action();
                    return XplatUIMine.Pointer;
                });

                MoveMouse(forms, box);
                Assert.AreEqual(StdCursor.IBeam, After(() => button.Enabled = false));
                Assert.AreEqual(StdCursor.IBeam, After(() => button.Cursor = Cursors.Hand));
                Assert.AreEqual(StdCursor.Cross, After(() => box.Cursor = Cursors.Cross), "the one under the mouse");
                MoveMouse(forms, button);
                Assert.AreEqual(StdCursor.Default, XplatUIMine.Pointer, "a disabled button");
                MoveMouse(forms, form, 200, 200);
                Assert.AreEqual(StdCursor.SizeAll, After(() => form.Cursor = Cursors.SizeAll), "the form");
                MoveMouse(forms, button);
                Assert.AreEqual(StdCursor.SizeAll, XplatUIMine.Pointer, "the form's, over a disabled button");
            }
        }

        // Sets the pointer in each move, as the HUD does over what can be clicked.
        sealed class Clickable : Control
        {
            protected override void OnMouseMove(MouseEventArgs e) => Cursor.Current = Cursors.Hand;
        }

        [TestMethod]
        public void TheLastPointerCounts()
        {
            var clickable = new Clickable { Size = new Size(50, 20) };
            var plain = new Label { Top = 50 };
            var form = new Form();
            form.Controls.AddRange(new Control[] { clickable, plain });
            using (var forms = FormsThread.Run(form))
            {
                for (var x = 5; x < 8; x++)
                {
                    MoveMouse(forms, clickable, x);
                    Assert.AreEqual(StdCursor.Hand, XplatUIMine.Pointer);
                }

                MoveMouse(forms, plain);
                Assert.AreEqual(StdCursor.Default, XplatUIMine.Pointer, "after it");
                forms.Ask(() => Cursor.Current = Cursors.WaitCursor);
                Assert.AreEqual(StdCursor.WaitCursor, XplatUIMine.Pointer, "while it works");
                forms.Ask(() =>
                {
                    Cursor.Hide();
                    Cursor.Show();
                    return 0;
                });
            }
        }

        [TestMethod]
        public void AnotherThreadCanStopATimer()
        {
            using (var forms = FormsThread.Run(new Form()))
                for (var time = Stopwatch.StartNew(); time.ElapsedMilliseconds < 2000;)
                {
                    var timers = forms.Ask(() => Enumerable.Range(0, 300)
                        .Select(i => new System.Windows.Forms.Timer { Interval = 60000, Enabled = true }).ToArray());
                    foreach (var timer in timers)
                        timer.Stop();
                }
        }

        // It waits for the next form that is activated.
        [TestMethod]
        public void AThreadWithoutFormsCanStartATimer()
        {
            var form = new Form();
            using (var forms = FormsThread.Run(form))
            {
                var end = false;
                var other = new Thread(() =>
                {
                    while (!Volatile.Read(ref end))
                        new System.Windows.Forms.Timer { Interval = 60000, Enabled = true }.Stop();
                });
                other.Start();
                try
                {
                    for (var time = Stopwatch.StartNew(); time.ElapsedMilliseconds < 2000;)
                        forms.Ask(() =>
                        {
                            XplatUI.driver.Activate(form.Handle);
                            return 0;
                        });
                }
                finally
                {
                    Volatile.Write(ref end, true);
                    other.Join();
                }

                var kept = Hwnd.ObjectFromHandle(forms.Ask(() => form.Handle)).Queue.timer_list;
                lock (kept.SyncRoot)
                    Assert.AreEqual(0, kept.Cast<System.Windows.Forms.Timer>().Count(timer => timer.Interval == 60000), "stopped timers are kept");
            }
        }

        [DataTestMethod]
        [DataRow(Orientation.Vertical, StdCursor.VSplit, Msg.WM_LBUTTONDOWN)]
        [DataRow(Orientation.Horizontal, StdCursor.HSplit, Msg.WM_LBUTTONDOWN)]
        [DataRow(Orientation.Vertical, StdCursor.VSplit, Msg.WM_LBUTTONDBLCLK)]
        public void ASplitterShowsThatItCanBeDraggedAndWhereTo(Orientation orientation, StdCursor pointer, Msg press)
        {
            var split = new SplitContainer { Size = new Size(300, 300), Orientation = orientation, SplitterDistance = 100 };
            var form = new Form { ClientSize = new Size(400, 400) };
            form.Controls.Add(split);
            using (var forms = FormsThread.Run(form))
            {
                var bar = forms.Ask(() => split.SplitterRectangle);
                var way = orientation == Orientation.Vertical ? new Size(50, 0) : new Size(0, 50);
                var from = new Point(bar.X + 1, bar.Y + 1);
                var to = from + way;
                MoveMouse(forms, split, from.X, from.Y);
                Assert.AreEqual(pointer, XplatUIMine.Pointer, "over it");
                Mouse(forms, press, split, from.X, from.Y, 1);
                Assert.IsFalse(XplatUIMine.DraggedLine(out _), "it has not moved yet");
                for (var part = 1; part <= 5; part++)
                {
                    XplatUIMine.PaintPending = false;
                    Mouse(forms, Msg.WM_MOUSEMOVE, split, from.X + way.Width * part / 5, from.Y + way.Height * part / 5, 1);
                    Assert.IsTrue(XplatUIMine.PaintPending, "no frame is asked for");
                }

                Assert.AreEqual(pointer, XplatUIMine.Pointer, "while it is dragged");
                Assert.IsTrue(XplatUIMine.DraggedLine(out var line), "no line");
                Assert.AreEqual(forms.Ask(() => split.RectangleToScreen(new Rectangle(bar.Location + way, bar.Size))), line);
                XplatUIMine.PaintPending = false;
                Mouse(forms, Msg.WM_LBUTTONUP, split, to.X, to.Y);
                Assert.IsFalse(XplatUIMine.DraggedLine(out _), "the line stays");
                Assert.IsTrue(XplatUIMine.PaintPending, "no frame without the line is asked for");
                Assert.AreEqual(150, forms.Ask(() => split.SplitterDistance));

                // nor does it come back with another button, or when a control takes it away after the release
                Mouse(forms, Msg.WM_RBUTTONDOWN, split, 250, 250, 2);
                Assert.IsFalse(XplatUIMine.DraggedLine(out _), "it comes back");
                Mouse(forms, Msg.WM_RBUTTONUP, split, 250, 250);
                forms.Ask(() =>
                {
                    XplatUI.driver.DrawReversibleRectangle(split.Handle, bar, 1);
                    return 0;
                });
                Mouse(forms, Msg.WM_RBUTTONDOWN, split, 250, 250, 2);
                Assert.IsFalse(XplatUIMine.DraggedLine(out _), "it comes back after the release");
                Mouse(forms, Msg.WM_RBUTTONUP, split, 250, 250);
            }
        }

        [TestMethod]
        public void TextCursorBlinks()
        {
            var box = new TextBox { Text = "ab", Location = new Point(20, 30), ForeColor = Color.Lime };
            var other = new Button { Top = 100 };
            var form = new Form();
            // the HUD paints all the time too
            form.Controls.AddRange(new Control[] { box, other, new Restless { Top = 200 } });
            using (var forms = FormsThread.Run(form))
            {
                bool Seen(bool seen) => SpinWait.SpinUntil(() => XplatUIMine.TextCursor(out _, out _) == seen, 2000);

                forms.Ask(() => box.Focus());
                for (var i = 0; i < 2; i++)
                {
                    Assert.IsTrue(Seen(true), "not seen");
                    XplatUIMine.TextCursor(out var at, out var color);
                    var around = forms.Ask(() => box.RectangleToScreen(box.ClientRectangle));
                    Assert.IsTrue(at.Width >= 1 && at.Height > 5 && around.Contains(at), at + " in " + around);
                    Assert.AreEqual(Color.Lime, color);
                    XplatUIMine.PaintPending = false;
                    Assert.IsTrue(Seen(false), "always seen");
                    var away = Stopwatch.StartNew();
                    Assert.IsTrue(XplatUIMine.PaintPending, "no frame is asked for");
                    Thread.Sleep(200);
                    // a busy computer can sleep for longer, and it is back after half a second
                    Assert.IsFalse(XplatUIMine.TextCursor(out _, out _) && away.ElapsedMilliseconds < 400, "away for a moment only");
                }

                forms.Ask(() => other.Focus());
                Assert.IsFalse(Seen(true), "without the focus");
            }
        }

        [TestMethod]
        public void TextCursorStaysInsideWhatIsSeen()
        {
            var box = new TextBox { Top = 30 };
            var panel = new Panel { Size = new Size(200, 100) };
            panel.Controls.Add(box);
            var form = new Form();
            form.Controls.Add(panel);
            using (var forms = FormsThread.Run(form))
            {
                forms.Ask(() => box.Focus());
                var caret = Rectangle.Empty;
                Assert.IsTrue(SpinWait.SpinUntil(() => XplatUIMine.TextCursor(out caret, out _), 2000));
                caret = forms.Ask(() => box.RectangleToClient(caret));
                // scrolled out of the panel, and just out of it
                foreach (var top in new[] { 150, panel.Height - caret.Y })
                {
                    forms.Ask(() => box.Top = top);
                    Assert.IsFalse(SpinWait.SpinUntil(() => XplatUIMine.TextCursor(out _, out _), 1100), "at " + top);
                }
            }
        }

        [TestMethod]
        public void ClipboardGoesThroughTheHost()
        {
            string kept = null;
            XplatUI.ClipboardSetContent = (primary, data, copy) =>
            {
                if (!primary)
                    kept = (string) ((IDataObject) data).GetData(DataFormats.UnicodeText);
            };
            XplatUI.ClipboardGetContent = primary => new DataObject(DataFormats.UnicodeText, kept);
            XplatUI.ClipboardGetFormats = primary => new[] { DataFormats.UnicodeText };
            XplatUI.ClipboardClear = primary => kept = null;
            try
            {
                var from = new TextBox { Text = "ab" };
                var to = new TextBox { Top = 50 };
                var form = new Form();
                form.Controls.AddRange(new Control[] { from, to });
                using (var forms = FormsThread.Run(form))
                {
                    forms.Ask(() =>
                    {
                        from.SelectAll();
                        from.Copy();
                        return 0;
                    });
                    Assert.AreEqual("ab", kept);
                    kept = "Aé@";
                    Assert.AreEqual("Aé@", forms.Ask(() =>
                    {
                        to.Paste();
                        return to.Text;
                    }));
                    Assert.AreEqual("Aé@", forms.Ask(Clipboard.GetText));
                    Assert.IsTrue(forms.Ask(Clipboard.ContainsText));

                    // A line that is copied from a table or a terminal has its end with it. A box of one line takes the
                    // first line alone, as on Windows: a second one is not seen, and stays when the text is written over.
                    foreach (var end in new[] { "\n", "\r\n", "\r", "\r\n34\r\n" })
                    {
                        kept = "825" + end;
                        Assert.AreEqual("825", forms.Ask(() =>
                        {
                            to.Multiline = false;
                            to.SelectAll();
                            to.Paste();
                            return to.Text;
                        }));
                        Assert.AreEqual(1, forms.Ask(() => to.Lines.Length));
                    }
                    kept = "12\n34";
                    Assert.AreEqual("12|34", forms.Ask(() =>
                    {
                        to.Multiline = true;
                        to.SelectAll();
                        to.Paste();
                        return string.Join("|", to.Lines);
                    }));
                }
            }
            finally
            {
                XplatUI.ClipboardSetContent = null;
                XplatUI.ClipboardGetContent = null;
                XplatUI.ClipboardGetFormats = null;
                XplatUI.ClipboardClear = null;
            }
        }

        // Each cell has a number, and is painted in the colour of that number.
        sealed class Cells : Control
        {
            const int Side = 10, Across = 10;
            public const int Count = Across * Across;
            public readonly int[] Numbers = new int[Count];

            public Cells() => Size = new Size(Side * Across, Side * Across);

            public static Rectangle Cell(int i) => new Rectangle(i % Across * Side, i / Across * Side, Side, Side);

            // All cells are drawn: only what is inside the clip changes on the window.
            protected override void OnPaint(PaintEventArgs e)
            {
                for (var i = 0; i < Count; i++)
                    using (var brush = new SolidBrush(Color.FromArgb(unchecked((int) 0xff000000) | Numbers[i])))
                        e.Graphics.FillRectangle(brush, Cell(i));
            }

            // The number that the window shows in each cell.
            public int[] Painted()
            {
                lock (XplatUIMine.paintlock)
                    using (var bitmap = SKBitmap.FromImage(Hwnd.ObjectFromHandle(Handle).hwndbmp))
                    {
                        var painted = new int[Count];
                        for (var i = 0; i < Count; i++)
                        {
                            var colour = bitmap.GetPixel(Cell(i).X + Side / 2, Cell(i).Y + Side / 2);
                            painted[i] = colour.Red << 16 | colour.Green << 8 | colour.Blue;
                        }

                        return painted;
                    }
            }
        }

        [TestMethod]
        public void EveryAreaIsPainted()
        {
            var cells = new Cells();
            var form = new Form();
            form.Controls.Add(cells);
            using (var forms = FormsThread.Run(form))
            {
                var random = new Random();
                Pester(() =>
                {
                    var i = random.Next(Cells.Count);
                    cells.Numbers[i]++;
                    cells.Invalidate(Cells.Cell(i));
                });
                CollectionAssert.AreEqual(cells.Numbers, forms.Ask(cells.Painted));
            }
        }

        // Does it from another thread without pause for 5 s, and then waits 200 ms.
        static void Pester(Action action)
        {
            var other = new Thread(() =>
            {
                var time = Stopwatch.StartNew();
                while (time.ElapsedMilliseconds < 5000)
                    action();
            });
            other.Start();
            other.Join();
            Thread.Sleep(200);
        }

        // A list that is filled anew gives each of its boxes a tip.
        [TestMethod]
        public void AToolTipKeepsNoControlThatIsGone()
        {
            using (var forms = FormsThread.Run(new Form()))
            {
                var tips = forms.Ask(() => new ToolTip());
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                WeakReference Gone()
                {
                    using (var box = new CheckBox())
                    {
                        tips.SetToolTip(box, "its name");
                        return new WeakReference(box);
                    }
                }

                var gone = Enumerable.Range(0, 10).Select(i => forms.Ask(Gone)).ToArray();
                SpinWait.SpinUntil(() =>
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    return !gone.Any(box => box.IsAlive);
                }, 2000);
                forms.Ask(() =>
                {
                    tips.Dispose();
                    return 0;
                });
                Assert.AreEqual(0, gone.Count(box => box.IsAlive));
            }
        }

        // As on Windows. A page or a dialog ends without a word to its tips.
        [TestMethod]
        public void AToolTipsWindowGoesWithIt()
        {
            using (var forms = FormsThread.Run(new Form()))
            {
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                void Open()
                {
                    using (var page = new Form())
                    using (var button = new Button())
                    {
                        page.Controls.Add(button);
                        new ToolTip().SetToolTip(button, "what it does");
                        page.Show();
                    }
                }

                var before = Hwnd.windows.Count;
                for (var i = 0; i < 10; i++)
                    forms.Ask(() =>
                    {
                        Open();
                        return 0;
                    });
                SpinWait.SpinUntil(() =>
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    return Hwnd.windows.Count == before;
                }, 2000);
                Assert.AreEqual(before, Hwnd.windows.Count);
            }
        }

        // A program's one window has the lists of all the pages that it ever showed.
        [TestMethod]
        public void AListGoesWithItsPage()
        {
            var form = new Form();
            using (var forms = FormsThread.Run(form))
            {
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                WeakReference Open()
                {
                    var page = new UserControl();
                    var list = new ComboBox { DataSource = new List<string> { "one", "two" } };
                    page.Controls.Add(list);
                    form.Controls.Add(page);
                    Assert.AreEqual(2, list.Items.Count);
                    page.Dispose();
                    return new WeakReference(list);
                }

                var gone = Enumerable.Range(0, 10).Select(i => forms.Ask(Open)).ToArray();
                forms.Ask(() => 0);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                // the last one can still be in a field of the forms
                Assert.IsTrue(gone.Count(list => list.IsAlive) <= 1, gone.Count(list => list.IsAlive) + " of 10 stay");
            }
        }

        // A worker calls a page that closes at the same moment.
        [TestMethod]
        public void ACallToAWindowThatIsGoneEnds()
        {
            var form = new Form();
            using (var forms = FormsThread.Run(form))
            {
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                (Thread worker, Exception[] thrown, WeakReference kept) Open()
                {
                    var page = new UserControl();
                    form.Controls.Add(page);
                    var thrown = new Exception[1];
                    var worker = new Thread(() =>
                    {
                        try
                        {
                            page.Invoke((Action) (() => { }));
                        }
                        catch (Exception e)
                        {
                            thrown[0] = e;
                        }
                    }) { IsBackground = true };
                    worker.Start();
                    page.BeginInvoke((Action) page.Update);
                    // it waits now for this thread
                    SpinWait.SpinUntil(() => worker.ThreadState.HasFlag(System.Threading.ThreadState.WaitSleepJoin), 2000);
                    page.Dispose();
                    return (worker, thrown, new WeakReference(page));
                }

                var (waits, heard, left) = forms.Ask(Open);
                Assert.IsTrue(waits.Join(3000), "it waits forever");
                Assert.IsInstanceOfType(heard[0], typeof(ObjectDisposedException));
                // the forms' thread can be at its last message for it still
                Assert.IsTrue(SpinWait.SpinUntil(() =>
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    return !left.IsAlive;
                }, 5000), "the page stays");
            }
        }
    }
}
