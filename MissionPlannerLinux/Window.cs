using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using MissionPlanner;
using SkiaSharp;

namespace MissionPlannerLinux
{
    // The window, and the loop of its thread. That thread alone touches SDL and the graphics chip, and it never
    // waits for Mission Planner's, so the window moves and answers while a page works.
    sealed class Window : IDisposable
    {
        readonly IntPtr window;
        readonly uint wakes;
        readonly int stencil;
        readonly Composer composer = new Composer();
        readonly Input input = new Input();
        readonly Frames frames = new Frames();
        readonly ConcurrentQueue<Action> asked = new ConcurrentQueue<Action>();
        Size size;
        GRBackendRenderTarget target;
        SKSurface surface;
        StdCursor pointer;
        string title;

        public GRContext Chip { get; }

        // Set when the system wants the program to end.
        public volatile bool Ends;

        public Window(string title)
        {
            // Wayland needs no Xwayland in between. The variable of the same name goes before this.
            Sdl.SDL_SetHint("SDL_VIDEODRIVER", "wayland,x11");
            // The window's class, which a desktop finds the icon by, is the name of the program's file.
            Sdl.Check(Sdl.SDL_Init(Sdl.InitVideo) == 0);
            wakes = Sdl.SDL_RegisterEvents(1);
            Sdl.SDL_GL_SetAttribute(Sdl.GlStencilSize, 8);
            Sdl.Check(Sdl.SDL_GetDisplayUsableBounds(0, out var screen) == 0);
            // This is its size when it is no longer maximized. SDL takes the size that it has for that when it gets its
            // smallest one, so it is maximized after that.
            window = Sdl.SDL_CreateWindow(title, screen.X, screen.Y, screen.Width * 3 / 4, screen.Height * 3 / 4,
                Sdl.WindowOpenGl | Sdl.WindowResizable);
            Sdl.Check(window != IntPtr.Zero);
            Sdl.SDL_SetWindowMinimumSize(window, Planner.Smallest.Width, Planner.Smallest.Height);
            Sdl.SDL_MaximizeWindow(window);
            Sdl.Check(Sdl.SDL_GL_CreateContext(window) != IntPtr.Zero);
            Sdl.SDL_GL_GetAttribute(Sdl.GlStencilSize, out stencil);
            Sdl.SDL_GL_SetSwapInterval(1);
            Sdl.SDL_StartTextInput();
            Chip = GRContext.CreateGl(GRGlInterface.Create(Sdl.SDL_GL_GetProcAddress)) ??
                   throw new InvalidOperationException("there is no OpenGL that Skia can use");
            Resized();
        }

        // Ends the loop's sleep. Any thread may call it.
        public void Wake()
        {
            var e = new Sdl.Event { Type = wakes };
            Sdl.SDL_PushEvent(ref e);
        }

        // Runs it on the window's thread, and waits for the answer, but not for ever.
        public T Ask<T>(Func<T> question)
        {
            T answer = default;
            var done = new ManualResetEventSlim();
            asked.Enqueue(() =>
            {
                answer = question();
                done.Set();
            });
            Wake();
            done.Wait(1000);
            return answer;
        }

        public void Run(Thread planner)
        {
            while (planner.IsAlive)
            {
                // it looks around ten times a second without a cause, and sooner when it waits for something
                if (Sdl.SDL_WaitEventTimeout(out var e, composer.Waits || input.Waits || Ends ? 20 : 100) != 0)
                    do
                        Take(e);
                    while (Sdl.SDL_PollEvent(out e) != 0);
                input.MouseRests();
                while (asked.TryDequeue(out var action))
                    action();

                Planner.Maximize();
                if (Ends)
                    Planner.End();
                ShowPointer();
                ShowTitle();
                if (XplatUIMine.PaintPending || composer.Waits)
                    Draw();
                // Skia keeps what it drew until 256 MB are full, and a small computer's chip has the computer's memory
                Chip.PurgeUnusedResources(5000);
            }
        }

        void Take(in Sdl.Event e)
        {
            if (e.Type == Sdl.Quit)
                Planner.Close();
            else if (e.Type == Sdl.WindowEvent && e.Window == Sdl.WindowSizeChanged)
            {
                Resized();
                Planner.Fill();
            }
            else if (e.Type == Sdl.WindowEvent && e.Window == Sdl.WindowExposed)
                XplatUIMine.PaintPending = true;
            else
                input.Take(e, size);
        }

        void Resized()
        {
            Sdl.SDL_GL_GetDrawableSize(window, out var width, out var height);
            size = new Size(Math.Max(1, width), Math.Max(1, height));
            surface?.Dispose();
            target?.Dispose();
            target = new GRBackendRenderTarget(size.Width, size.Height, 0, stencil,
                new GRGlFramebufferInfo(0, SKColorType.Rgba8888.ToGlSizedFormat()));
            surface = SKSurface.Create(Chip, target, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888) ??
                      throw new InvalidOperationException("Skia cannot draw into the window");
            Planner.SetScreen(size);
            XplatUIMine.PaintPending = true;
        }

        // The main form's, which names the version and the connected aircraft's firmware. Its own frame is not seen.
        void ShowTitle()
        {
            if (MainV2.instance?.Text is { Length: > 0 } text && text != title)
                Sdl.SDL_SetWindowTitle(window, title = text);
        }

        void Draw()
        {
            // in this order, or a paint that comes now would be in no frame
            XplatUIMine.PaintPending = false;
            Hwnd.PlayRecorded();
            if (!composer.Draw(surface.Canvas))
                return;
            Chip.Flush();
            Sdl.SDL_GL_SwapWindow(window);
            frames.Shown();
        }

        readonly IntPtr[] shapes = new IntPtr[12];

        void ShowPointer()
        {
            if (XplatUIMine.Pointer == pointer)
                return;
            pointer = XplatUIMine.Pointer;
            var shape = pointer switch
            {
                StdCursor.IBeam => 1,
                StdCursor.WaitCursor => 2,
                StdCursor.Cross => 3,
                StdCursor.AppStarting => 4,
                StdCursor.SizeNWSE => 5,
                StdCursor.SizeNESW => 6,
                StdCursor.SizeWE or StdCursor.VSplit => 7,
                StdCursor.SizeNS or StdCursor.HSplit => 8,
                StdCursor.SizeAll => 9,
                StdCursor.No => 10,
                StdCursor.Hand => 11,
                _ => 0
            };
            if (shapes[shape] == IntPtr.Zero)
                shapes[shape] = Sdl.SDL_CreateSystemCursor(shape);
            Sdl.SDL_SetCursor(shapes[shape]);
        }

        public void Dispose() => Sdl.SDL_DestroyWindow(window);
    }
}
