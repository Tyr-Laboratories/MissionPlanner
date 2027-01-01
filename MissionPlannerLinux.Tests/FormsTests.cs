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
