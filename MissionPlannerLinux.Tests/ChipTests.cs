using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.Projections;
using GMap.NET.WindowsForms;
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
            return Picture(form);
        }

        // What a host shows of it now.
        static SKBitmap Picture(Form form) => Chip.Ask(() =>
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
                var form = Bare(900, 800, new ConfigPlanner { Dock = DockStyle.Fill });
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
                Recorder = ((SKPictureRecorder) e.Tag).RecordingCanvas.Handle;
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

        // It paints nothing, so what lies under it would be seen.
        sealed class Nothing : Control
        {
            public Nothing() => SetStyle(ControlStyles.Opaque, true);
        }

        // As on Windows. A page has a dozen windows of its full size, and the chip would fill each one.
        [TestMethod]
        public void AWindowIsNotDrawnUnderItsChildren()
        {
            var form = Bare(300, 200, new Nothing { Bounds = new Rectangle(0, 0, 140, 200) }, new Nothing { Bounds = new Rectangle(160, 0, 140, 150) });
            form.BackColor = Color.Red;
            using (var forms = FormsThread.Run(form))
            using (var picture = Picture(form, forms))
            {
                Assert.AreEqual(SKColors.Red, picture.GetPixel(150, 100), "between them");
                Assert.AreEqual(SKColors.Red, picture.GetPixel(200, 170), "below the second");
                Assert.AreNotEqual(SKColors.Red, picture.GetPixel(70, 100), "under the first");
                Assert.AreNotEqual(SKColors.Red, picture.GetPixel(200, 100), "under the second");
            }
        }

        // A tree does not paint itself when it grows, and leaves that to the system.
        [DataTestMethod]
        [DataRow(BorderStyle.None)]
        [DataRow(BorderStyle.Fixed3D)]
        public void WhatGrowsIsPainted(BorderStyle border)
        {
            var tree = new TreeView { Size = new Size(300, 200), BackColor = Color.Blue, BorderStyle = border };
            var form = Bare(400, 300, tree);
            form.BackColor = Color.Red;
            using (var forms = FormsThread.Run(form))
            {
                Picture(form, forms).Dispose();
                using (var before = forms.Ask(() =>
                       {
                           tree.Size = new Size(380, 280);
                           return Picture(form);
                       }))
                    Assert.AreEqual(SKColors.Red, before.GetPixel(350, 250), "its parent, as long as it is not painted");
                using (var picture = Picture(form, forms))
                    Assert.AreEqual(SKColors.Blue, picture.GetPixel(350, 250), "the new part");
            }
        }

        [DataTestMethod]
        [DataRow(BorderStyle.None)]
        [DataRow(BorderStyle.Fixed3D)]
        public void WhatGrowsWhileItIsHiddenIsPainted(BorderStyle border)
        {
            var tabs = new TabControl { Dock = DockStyle.Fill, TabPages = { new TabPage("one"), new TabPage("two") } };
            tabs.TabPages[1].Controls.Add(new TreeView { Dock = DockStyle.Fill, BackColor = Color.Blue, BorderStyle = border });
            var form = Bare(300, 200, tabs);
            using (var forms = FormsThread.Run(form))
            {
                void Show(int tab)
                {
                    forms.Ask(() => tabs.SelectedIndex = tab);
                    Picture(form, forms).Dispose();
                }

                Show(1);
                Show(0);
                forms.Ask(() => form.ClientSize = new Size(400, 300));
                Picture(form, forms).Dispose();
                Show(1);
                using (var picture = Picture(form, forms))
                {
                    Assert.AreEqual(SKColors.Blue, picture.GetPixel(100, 100), "the old part");
                    Assert.AreEqual(SKColors.Blue, picture.GetPixel(350, 250), "the new part");
                }
            }
        }

        [TestMethod]
        public void ATreeShowsItsPicturesAndItsCorner()
        {
            var yellow = new Bitmap(16, 16);
            using (var graphics = Graphics.FromImage(yellow))
                graphics.Clear(Color.Yellow);
            var pictures = new ImageList { TransparentColor = Color.Transparent };
            pictures.Images.Add("folder", yellow);
            var tree = new TreeView { Size = new Size(200, 200), ImageList = pictures, ImageIndex = 0, BackColor = Color.Black };
            for (var i = 0; i < 40; i++)
                tree.Nodes.Add("a node with a name that is longer than the tree is wide " + i);
            var form = Bare(200, 200, tree);
            using (var forms = FormsThread.Run(form))
            using (var picture = Picture(form, forms))
            {
                Save(picture, "tree.png");
                Assert.IsTrue(picture.Pixels.Count(p => p == SKColors.Yellow) > 1000, "no pictures");
                Assert.AreNotEqual(SKColors.Black, picture.GetPixel(190, 190), "the corner between the scroll bars");
            }
        }

        // A form that fails as it is drawn.
        sealed class Faulty : Form
        {
            public int After;

            protected override CreateParams CreateParams =>
                After > 0 && --After == 0 ? throw new InvalidOperationException("as the test wants") : base.CreateParams;
        }

        [TestMethod]
        public void AFaultInAFrameIsNotInTheNextOne()
        {
            var form = new Faulty { ClientSize = new Size(200, 200) };
            var panel = new Panel { Size = new Size(100, 100) };
            panel.Controls.Add(new Panel { Size = new Size(50, 50) });
            form.Controls.Add(panel);
            using (var forms = FormsThread.Run(form))
            {
                Picture(form, forms).Dispose();
                form.After = 4; // asked for each of the three, and once for the frame
                var saved = Chip.Ask(() =>
                {
                    using (var surface = SKSurface.Create(Chip.Context, true, new SKImageInfo(200, 200)))
                    {
                        var before = surface.Canvas.SaveCount;
                        Assert.ThrowsException<InvalidOperationException>(() => FormsRender.DrawOntoCanvas(form.Handle, surface.Canvas, true));
                        return surface.Canvas.SaveCount - before;
                    }
                });
                Assert.AreEqual(0, saved, "its clip stays");
            }
        }

        // It leaves out a paint that comes too soon after the last one. In a new size it must not.
        [TestMethod]
        public void TheHudIsDrawnInItsNewSizeAtOnce()
        {
            var hud = new HUD { Size = new Size(200, 150), opengl = false };
            var form = Bare(400, 300, hud);
            using (var forms = FormsThread.Run(form))
            {
                Picture(form, forms).Dispose();
                forms.Ask(() =>
                {
                    Thread.Sleep(50);
                    hud.Refresh();
                    hud.Size = new Size(400, 300);
                    hud.Refresh();
                    return 0;
                });
                using (var picture = Picture(form, forms))
                {
                    Save(picture, "hud-new-size.png");
                    Assert.AreNotEqual(picture.GetPixel(380, 60), picture.GetPixel(380, 200), "sky and ground");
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

        // Tiles of two colours, as on a chess board.
        sealed class Chess : GMapProvider
        {
            static byte[] Tile(SKColor colour)
            {
                using (var bitmap = new SKBitmap(256, 256))
                {
                    bitmap.Erase(colour);
                    using (var data = bitmap.Encode(SKEncodedImageFormat.Png, 100))
                        return data.ToArray();
                }
            }

            readonly byte[][] tiles = { Tile(SKColors.Red), Tile(SKColors.Blue) };

            public override Guid Id { get; } = new Guid("6d6b3a6e-6c0f-4b7e-9a55-0f5a3c1f2e77");
            public override string Name => "Chess";
            public override PureProjection Projection => MercatorProjection.Instance;
            public override GMapProvider[] Overlays => new GMapProvider[] { this };

            public override PureImage GetTileImage(GPoint pos, int zoom) =>
                TileImageProxy.FromArray(tiles[(pos.X + pos.Y) % 2]);
        }

        [TestMethod]
        public void TheMapIsDrawn()
        {
            GMaps.Instance.Mode = AccessMode.ServerOnly;
            var map = new GMapControl
            {
                Size = new Size(600, 400), MapProvider = new Chess(), MinZoom = 1, MaxZoom = 18, Zoom = 5,
                Position = new PointLatLng(40, -95)
            };
            var form = Bare(600, 400, map);
            using (var forms = FormsThread.Run(form))
                Assert.IsTrue(SpinWait.SpinUntil(() =>
                {
                    using (var picture = Picture(form, forms))
                    {
                        Save(picture, "map.png");
                        return !picture.Pixels.Contains(SKColors.WhiteSmoke) && picture.Pixels.Contains(SKColors.Blue);
                    }
                }, 5000), "tiles are missing");
        }

        [TestMethod]
        public void TheLabelDrawsNoPictureOfItsOwn()
        {
            var label = new MyLabel { Text = "hdop 1.2", ForeColor = Color.Yellow, BackColor = Color.Black, Size = new Size(200, 30) };
            var form = Bare(200, 30, label);
            using (var forms = FormsThread.Run(form))
            using (var picture = Picture(form, forms))
            {
                Save(picture, "label.png");
                Assert.IsNull(label.Bitmap);
                Assert.IsTrue(picture.Pixels.Contains(SKColors.Yellow));
            }
        }

        // The page for the fail-safe rewrites the text of two labels there, before they are drawn.
        [TestMethod]
        public void TheLabelAndTheQuickTabStillSayThatTheyPaint()
        {
            foreach (var control in new Control[] { new MyLabel(), new QuickView() })
            {
                var painted = 0;
                control.Paint += (s, e) => Interlocked.Increment(ref painted);
                var form = Bare(100, 100, control);
                using (var forms = FormsThread.Run(form))
                    Picture(form, forms).Dispose();
                Assert.IsTrue(painted > 0, control.GetType().Name);
            }
        }

        // Lets other messages run in the middle of its paint, and so paints again in there.
        sealed class Nested : Control
        {
            bool inside;

            protected override void OnPaint(PaintEventArgs e)
            {
                if (!inside)
                {
                    inside = true;
                    Invalidate();
                    Application.DoEvents();
                    inside = false;
                }

                e.Graphics.FillRectangle(Brushes.Red, ClientRectangle);
            }
        }

        [TestMethod]
        public void APaintInsideAPaintIsDrawn()
        {
            var form = Bare(100, 100, new Nested { Size = new Size(100, 100) });
            using (var forms = FormsThread.Run(form))
            using (var picture = Picture(form, forms))
                Assert.AreEqual(SKColors.Red, picture.GetPixel(50, 50));
        }

        [TestMethod]
        public void ControlsCloseWhileTheChipDraws()
        {
            var form = Bare(500, 500);
            using (var forms = FormsThread.Run(form))
            {
                var closed = false;
                var handle = forms.Ask(() => form.Handle);
                var drawing = Task.Run(() => Chip.Ask(() =>
                {
                    var frames = 0;
                    using (var surface = SKSurface.Create(Chip.Context, true, new SKImageInfo(500, 500)))
                        for (; !Volatile.Read(ref closed); frames++)
                        {
                            Hwnd.PlayRecorded();
                            FormsRender.DrawOntoCanvas(handle, surface.Canvas, true);
                            Chip.Context.Flush();
                        }

                    return frames;
                }));
                for (var time = Stopwatch.StartNew(); time.ElapsedMilliseconds < 3000 && !drawing.IsCompleted;)
                    forms.Ask(() =>
                    {
                        var panel = new Panel { Size = form.Size };
                        panel.Controls.AddRange(Enumerable.Range(0, 50).Select(n => (Control) new Plain
                            { Bounds = new Rectangle(n % 10 * 50, n / 10 * 50, 50, 50) }).ToArray());
                        form.Controls.Add(panel);
                        panel.Refresh();
                        panel.Dispose();
                        return 0;
                    });
                Volatile.Write(ref closed, true);
                Assert.IsTrue(drawing.Result > 10, drawing.Result + " frames");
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

        // For a host that draws only what asks for it.
        [TestMethod]
        public void APaintThatCameTooLateForAFrameIsInTheNext()
        {
            var control = new Plain { Size = new Size(100, 100) };
            var form = Bare(100, 100, control);
            using (var forms = FormsThread.Run(form))
            using (var surface = Chip.Ask(() => SKSurface.Create(Chip.Context, true, new SKImageInfo(100, 100))))
            {
                Picture(form, forms).Dispose();
                forms.Ask(() =>
                {
                    control.Colour = Color.Blue;
                    control.Refresh();
                    return 0;
                });
                Chip.Ask(() => FormsRender.DrawOntoCanvas(form.Handle, surface.Canvas));
                Chip.Play();
                using (var image = Chip.Ask(() =>
                       {
                           FormsRender.DrawOntoCanvas(form.Handle, surface.Canvas);
                           return SKBitmap.FromImage(surface.Snapshot());
                       }))
                    Assert.AreEqual(SKColors.Blue, image.GetPixel(50, 50));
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
