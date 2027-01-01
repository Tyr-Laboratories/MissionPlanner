using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Controls;
using MissionPlanner.GCSViews.ConfigurationView;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    // The thread that owns the graphics chip, as a program's window has one.
    static class Chip
    {
        static readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
        static readonly Lazy<GRContext> context = new Lazy<GRContext>(() => Ask(Open));

        static Chip() => new Thread(() =>
        {
            foreach (var action in work.GetConsumingEnumerable())
                action();
        }) { IsBackground = true }.Start();

        static GRContext Open()
        {
            Sdl.Check(Sdl.SDL_Init(Sdl.InitVideo) == 0);
            var window = Sdl.SDL_CreateWindow("", 0, 0, 16, 16, Sdl.WindowOpenGl | Sdl.WindowHidden);
            Sdl.Check(window != IntPtr.Zero);
            Sdl.Check(Sdl.SDL_GL_CreateContext(window) != IntPtr.Zero);
            return GRContext.CreateGl(GRGlInterface.Create(Sdl.SDL_GL_GetProcAddress));
        }

        public static GRContext Context => context.Value;

        public static T Ask<T>(Func<T> question)
        {
            T answer = default;
            ExceptionDispatchInfo thrown = null;
            using (var done = new ManualResetEventSlim())
            {
                work.Add(() =>
                {
                    try
                    {
                        answer = question();
                    }
                    catch (Exception e)
                    {
                        thrown = ExceptionDispatchInfo.Capture(e);
                    }

                    done.Set();
                });
                done.Wait();
            }

            thrown?.Throw();
            return answer;
        }

        public static int Play() => Ask(() =>
        {
            Hwnd.PlayRecorded();
            Context.Flush();
            return Waiting;
        });

        public static int Waiting => (int) typeof(Hwnd)
            .GetProperty("Waiting", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
    }

    [TestClass]
    public class ChipTests
    {
        [TestInitialize]
        public void WithTheChip() => Hwnd.Gpu = Chip.Context;

        [TestCleanup]
        public void WithoutIt()
        {
            Chip.Play();
            Hwnd.Gpu = null;
        }

        // What a host shows of the form, once it has painted all that waits.
        static SKBitmap Picture(Form form, FormsThread forms)
        {
            Assert.IsTrue(SpinWait.SpinUntil(() => forms.Ask(() => Hwnd.ObjectFromHandle(form.Handle).Queue.Paint.Count) == 0, 5000));
            return Chip.Ask(() =>
            {
                Hwnd.PlayRecorded();
                var info = new SKImageInfo(form.Width, form.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
                using (var surface = Hwnd.Gpu == null ? SKSurface.Create(info) : SKSurface.Create(Chip.Context, true, info))
                {
                    FormsRender.DrawOntoCanvas(form.Handle, surface.Canvas, true);
                    using (var image = surface.Snapshot())
                        return SKBitmap.FromImage(image);
                }
            });
        }

        static void Save(SKBitmap picture, string name)
        {
            using (var file = File.Create(Path.Combine(Environment.GetEnvironmentVariable("PICTURES") ?? ".", name)))
                picture.Encode(file, SKEncodedImageFormat.Png, 100);
        }

        static Form Bare(int width, int height, params Control[] controls)
        {
            var form = new Form
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                ClientSize = new Size(width, height)
            };
            form.Controls.AddRange(controls);
            return form;
        }

        static object Field(object of, string name)
        {
            for (var type = of.GetType(); ; type = type.BaseType)
                if (type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } field)
                    return field.GetValue(of);
        }

        [TestMethod]
        public void SamePictureAsTheCpu()
        {
            SKBitmap Page(string name)
            {
                var form = Bare(1000, 800, new ConfigPlanner { Dock = DockStyle.Fill });
                using (var forms = FormsThread.Run(form))
                {
                    var picture = Picture(form, forms);
                    Save(picture, name);
                    return picture;
                }
            }

            using (var chip = Page("planner-chip.png"))
            {
                Hwnd.Gpu = null;
                using (var cpu = Page("planner-cpu.png"))
                {
                    Assert.IsTrue(cpu.Pixels.Distinct().Count() > 20, "the page is empty");
                    var differ = cpu.Pixels.Zip(chip.Pixels, (a, b) => Math.Max(Math.Abs(a.Red - b.Red),
                        Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue)))).Count(d => d > 16);
                    Assert.IsTrue(differ <= cpu.Pixels.Length / 100, differ + " pixels differ");
                }
            }
        }

        sealed class Buffered : Control
        {
            public IntPtr Canvas, Recorder;

            public Buffered() => DoubleBuffered = true;

            protected override void OnPaint(PaintEventArgs e)
            {
                Canvas = e.Graphics._image.Handle;
                Recorder = ((SKPictureRecorder) Field(Hwnd.ObjectFromHandle(Handle), "recorder")).RecordingCanvas.Handle;
            }
        }

        [TestMethod]
        public void NothingIsDrawnOnTheCpu()
        {
            var control = new Buffered();
            using (var forms = FormsThread.Run(Bare(100, 100, control)))
            {
                forms.Ask(() =>
                {
                    control.Refresh();
                    return 0;
                });
                Assert.AreNotEqual(IntPtr.Zero, control.Canvas);
                Assert.AreEqual(control.Recorder, control.Canvas);
                Assert.IsNull(Field(control, "backbuffer"));
                Assert.IsNull(Field(Hwnd.ObjectFromHandle(forms.Ask(() => control.Handle)), "paintSurface"));
            }
        }

        [TestMethod]
        public void TheHudDrawsNoPictureOfItsOwn()
        {
            var hud = new HUD { Size = new Size(400, 300), opengl = false };
            var form = Bare(400, 300, hud);
            using (var forms = FormsThread.Run(form))
            {
                // its first frame goes through its own picture, which its video stream starts with
                Picture(form, forms).Dispose();
                forms.Ask(() =>
                {
                    using (var g = Graphics.FromImage(hud.objBitmap))
                        g.Clear(Color.Transparent);
                    Thread.Sleep(50);
                    hud.Refresh();
                    return 0;
                });
                using (var picture = Picture(form, forms))
                {
                    Save(picture, "hud.png");
                    Assert.IsTrue(picture.Pixels.Distinct().Count() > 20, "the HUD is empty");
                    Assert.AreEqual(0, hud.objBitmap.GetPixel(200, 20).A + hud.objBitmap.GetPixel(200, 280).A);
                }
            }
        }

        [TestMethod]
        public void TheQuickTabDrawsNoPictureOfItsOwn()
        {
            var view = new QuickView { desc = "Altitude", number = 123.4, numberColor = Color.Yellow, ForeColor = Color.White, Size = new Size(200, 100) };
            var form = Bare(200, 100, view);
            form.BackColor = Color.Black;
            using (var forms = FormsThread.Run(form))
            using (var picture = Picture(form, forms))
            {
                Save(picture, "quick.png");
                Assert.IsNull(view.Bitmap);
                Assert.IsTrue(picture.Pixels.Contains(SKColors.Yellow), "the number");
                Assert.IsTrue(picture.Pixels.Contains(SKColors.White), "its name");
            }
        }

        [TestMethod]
        public void HiddenControlsDoNotPileUp()
        {
            var hidden = new Control { Size = new Size(50, 50) };
            var cover = new Control { Size = new Size(100, 100) };
            using (var forms = FormsThread.Run(Bare(100, 100, cover, hidden)))
            {
                forms.Ask(() =>
                {
                    for (var i = 0; i < 500; i++)
                        hidden.Refresh();
                    return 0;
                });
                Assert.IsTrue(Chip.Waiting >= 500);
                Assert.AreEqual(0, Chip.Play());
            }
        }

        // Fills itself with one colour.
        sealed class Plain : Control
        {
            public Color Colour = Color.Red;

            protected override void OnPaint(PaintEventArgs e)
            {
                using (var brush = new SolidBrush(Colour))
                    e.Graphics.FillRectangle(brush, ClientRectangle);
            }
        }

        [TestMethod]
        public void WhatIsNotPaintedStays()
        {
            var control = new Plain { Size = new Size(100, 100) };
            var form = Bare(200, 200, control);
            using (var forms = FormsThread.Run(form))
            {
                Picture(form, forms).Dispose();
                forms.Ask(() =>
                {
                    control.Colour = Color.Blue;
                    control.Invalidate(new Rectangle(0, 0, 50, 50));
                    return 0;
                });
                using (var picture = Picture(form, forms))
                {
                    Assert.AreEqual(SKColors.Blue, picture.GetPixel(25, 25));
                    Assert.AreEqual(SKColors.Red, picture.GetPixel(75, 75));
                }
            }
        }

        [TestMethod]
        public void AWindowTooLargeForTheChipIsShown()
        {
            var control = new Plain { Size = new Size(20, 40000) };
            var form = Bare(100, 100, control);
            using (var forms = FormsThread.Run(form))
            using (var picture = Picture(form, forms))
                Assert.AreEqual(SKColors.Red, picture.GetPixel(10, 50));
        }

        [TestMethod]
        public void ClosedControlsGiveTheirMemoryBack()
        {
            var memory = new long[200];
            using (var forms = FormsThread.Run(Bare(100, 100)))
                for (var i = 0; i < memory.Length; i++)
                {
                    var form = forms.Ask(() =>
                    {
                        var shown = Bare(500, 500, Enumerable.Range(0, 50).Select(n => (Control) new Plain
                            { Bounds = new Rectangle(n % 10 * 50, n / 10 * 50, 50, 50) }).ToArray());
                        shown.Show();
                        shown.Refresh();
                        return shown;
                    });
                    Chip.Play();
                    forms.Ask(() =>
                    {
                        foreach (Control control in form.Controls)
                            control.Refresh();
                        form.Close();
                        return 0;
                    });
                    Chip.Play();
                    memory[i] = Chip.Ask(() =>
                    {
                        Chip.Context.GetResourceCacheUsage(out _, out var bytes);
                        return bytes;
                    });
                }

            Assert.AreEqual(memory[19], memory[199], memory[19] / 10, string.Join(" ", memory));
        }
    }
}
