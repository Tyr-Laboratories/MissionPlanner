using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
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

        public void Dispose()
        {
            form.BeginInvoke((Action) form.Close);
            Assert.IsTrue(thread.Join(10000), "the form did not close");
            if (Interlocked.Exchange(ref thrown, null) is { } e)
                throw new AssertFailedException("a control threw", e);
        }
    }

    [TestClass]
    public class FormsTests
    {
        sealed class Counter : Control
        {
            public int Paints;

            protected override void OnPaint(PaintEventArgs e) => Interlocked.Increment(ref Paints);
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
                var count = Volatile.Read(ref control.Paints);
                control.Invalidate();
                Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref control.Paints) > count, 1000),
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
                Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref other.Paints) > count, 1000));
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

        // As a host gives a move of the mouse, in the window's own pixels.
        static void MoveMouse(FormsThread forms, Control to, int x = 5, int y = 5)
        {
            forms.Ask(() =>
            {
                var at = to.PointToScreen(new Point(x, y));
                XplatUI.driver.SendMessage(IntPtr.Zero, Msg.WM_MOUSEMOVE, IntPtr.Zero, (IntPtr) (at.Y << 16 | at.X));
                Application.DoEvents();
                return 0;
            });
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
            var box = new TextBox();
            var button = new Button { Top = 50 };
            var form = new Form();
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
        public void TextCursorBlinks()
        {
            var box = new TextBox { Text = "ab", Location = new Point(20, 30) };
            var other = new Button { Top = 100 };
            var form = new Form();
            // the HUD paints all the time too
            form.Controls.AddRange(new Control[] { box, other, new Restless { Top = 200 } });
            using (var forms = FormsThread.Run(form))
            {
                bool Seen(bool seen) => SpinWait.SpinUntil(() => XplatUIMine.TextCursor(out _) == seen, 2000);

                forms.Ask(() => box.Focus());
                for (var i = 0; i < 2; i++)
                {
                    Assert.IsTrue(Seen(true), "not seen");
                    XplatUIMine.TextCursor(out var at);
                    var around = forms.Ask(() => box.RectangleToScreen(box.ClientRectangle));
                    Assert.IsTrue(at.Width >= 1 && at.Height > 5 && around.Contains(at), at + " in " + around);
                    XplatUIMine.PaintPending = false;
                    Assert.IsTrue(Seen(false), "always seen");
                    Assert.IsTrue(XplatUIMine.PaintPending, "no frame is asked for");
                    Thread.Sleep(200);
                    Assert.IsFalse(XplatUIMine.TextCursor(out _), "away for a moment only");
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
                Assert.IsTrue(SpinWait.SpinUntil(() => XplatUIMine.TextCursor(out caret), 2000));
                caret = forms.Ask(() => box.RectangleToClient(caret));
                // scrolled out of the panel, and just out of it
                foreach (var top in new[] { 150, panel.Height - caret.Y })
                {
                    forms.Ask(() => box.Top = top);
                    Assert.IsFalse(SpinWait.SpinUntil(() => XplatUIMine.TextCursor(out _), 1100), "at " + top);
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
    }
}
